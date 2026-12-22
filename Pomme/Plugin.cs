using System;
using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace Pomme;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    // --- Lecture ---
    public bool AppleOnly { get; set; } = true;
    public bool AnnounceInChat { get; set; }
    public bool ShowInDtr { get; set; }

    // --- Titre Honorific ---
    public bool HonorificTitle { get; set; }
    public bool HonorificArtist { get; set; } = true;
    public bool HonorificAbove { get; set; }
    public bool HonorificKeepOnPause { get; set; }
    public bool HonorificColored { get; set; } = true;
    public Vector3 HonorificColor { get; set; } = new(0.30f, 0.65f, 1.00f);
    public int HonorificAnimation { get; set; }  // 0 aucune, 1 vague, 2 pulsation, 3 fixe
    public int HonorificGradient { get; set; } = -1; // -1 deux couleurs, sinon un dégradé de Honorific
    public Vector3 HonorificGlowA { get; set; } = new(0.30f, 0.65f, 1.00f);
    public Vector3 HonorificGlowB { get; set; } = new(0.08f, 0.22f, 0.62f);

    // --- HUD ---
    public bool HudVisible { get; set; } = true;
    public bool HudLocked { get; set; }
    public bool HudClickThrough { get; set; }
    public bool HudCollapsed { get; set; }
    public bool HideInCombat { get; set; }
    public bool HideInDuty { get; set; }
    public bool HideWhenIdle { get; set; }
    public bool ShowAlbum { get; set; } = true;
    public bool ShowControls { get; set; } = true;
    public bool ShowProgress { get; set; } = true;
    public float HudOpacity { get; set; } = 0.97f;
    public float FontSize { get; set; } = 16f;
    public float CoverScale { get; set; } = 100f;
    public bool TextOutline { get; set; } = true;
    public float OutlineStrength { get; set; } = 0.90f;
    public bool HudBorder { get; set; } = true;

    // --- Apparence commune aux plugins (voir SharedLook) ---
    public int Theme { get; set; } // 1 : apparence du thème Carbone appliquée
    public bool SharedLook { get; set; }
    public long LookStamp { get; set; } // date du dernier changement, pour que le plus récent gagne

    public Vector4 AccentColor { get; set; } = new(0.30f, 0.65f, 1.00f, 1.00f);
}

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface Pi { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;

    private const string Command = "/pomme";

    private readonly WindowSystem windows = new("Pomme");
    private readonly HudWindow hud;
    private readonly SettingsWindow settings;
    internal readonly Configuration Config;
    internal readonly SharedLook Look;
    internal readonly MediaWatcher Watcher;
    internal readonly HonorificBridge Honorific;
    private readonly bool hasCommand;

    private string announced = "";
    private IDtrBarEntry? dtr;
    private string dtrText = "";

    public Plugin()
    {
        Config = Pi.GetPluginConfig() as Configuration ?? new();
        Watcher = new MediaWatcher(() => Config.AppleOnly);
        Honorific = new HonorificBridge(this);
        // Infobulles et menus au style commun de BetterChat, teintés de la couleur d'accent.
        Tip.Fonts.Init(Pi.UiBuilder.FontAtlas);
        Look = new SharedLook(Pi, Config, Save);
        hud = new HudWindow(this);
        settings = new SettingsWindow(this);
        windows.AddWindow(hud);
        windows.AddWindow(settings);
        hasCommand = Commands.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Afficher ou masquer le HUD. « /pomme config » ouvre les réglages, « /pomme lock » verrouille la position ; « /pomme pause », « /pomme suivant » et « /pomme precedent » commandent la lecture.",
        });
        Pi.UiBuilder.Draw += windows.Draw;
        Pi.UiBuilder.OpenMainUi += ToggleHud;
        Pi.UiBuilder.OpenConfigUi += ToggleSettings;
        Framework.Update += Update;
    }

    internal void Save() => Pi.SavePluginConfig(Config);

    internal void ToggleHud()
    {
        Config.HudVisible = !Config.HudVisible;
        Save();
    }

    internal void ToggleSettings() => settings.Toggle();

    internal void ResetHudPosition() => hud.ResetPosition();

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "config":
            case "reglages":
            case "réglages":
            case "settings":
                ToggleSettings();
                break;
            case "lock":
            case "verrou":
                Config.HudLocked = !Config.HudLocked;
                Save();
                break;
            case "pause":
            case "play":
            case "lecture":
                Watcher.Send(MediaCommand.Toggle);
                break;
            case "suivant":
            case "next":
                Watcher.Send(MediaCommand.Next);
                break;
            case "precedent":
            case "précédent":
            case "prev":
                Watcher.Send(MediaCommand.Previous);
                break;
            default:
                ToggleHud();
                break;
        }
    }

    private void Update(IFramework framework)
    {
        var now = Watcher.Current;

        // Annonce dans le chat : une fois par titre, au moment où il se met à jouer.
        if (now.State == PlayState.Playing && now.HasTrack && now.Key != announced)
        {
            announced = now.Key;
            if (Config.AnnounceInChat && ClientState.IsLoggedIn)
                Chat.Print(Line(now), "Pomme");
        }

        UpdateDtr(now);
        Honorific.Update(now);
    }

    /// <summary>« Titre · Artiste », sans l'artiste s'il est inconnu.</summary>
    internal static string Line(NowPlaying np) =>
        np.Artist.Length > 0 && np.Title.Length > 0 ? $"{np.Title} · {np.Artist}" : np.Title.Length > 0 ? np.Title : np.Artist;

    private void UpdateDtr(NowPlaying np)
    {
        if (!Config.ShowInDtr || !np.HasTrack)
        {
            if (dtr != null && dtr.Shown) dtr.Shown = false;
            return;
        }
        dtr ??= DtrBar.Get("Pomme");
        var text = Line(np);
        if (text.Length > 48) text = text[..47].TrimEnd() + "…";
        if (np.State == PlayState.Paused) text += " (pause)";
        if (text != dtrText)
        {
            dtrText = text;
            dtr.Text = new SeStringBuilder().AddText(text).Build();
            var tip = np.Album.Length > 0 ? $"{Line(np)}\n{np.Album}\n{np.Source}" : $"{Line(np)}\n{np.Source}";
            dtr.Tooltip = new SeStringBuilder().AddText(tip).Build();
        }
        if (!dtr.Shown) dtr.Shown = true;
    }

    /// <summary>Écran de chargement ou cinématique : le HUD s'efface comme le reste de l'interface du jeu.</summary>
    internal static bool HiddenByGame =>
        Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
        Condition[ConditionFlag.WatchingCutscene] ||
        Condition[ConditionFlag.WatchingCutscene78] ||
        Condition[ConditionFlag.BetweenAreas] ||
        Condition[ConditionFlag.BetweenAreas51];

    internal static bool InCombat => Condition[ConditionFlag.InCombat];

    internal static bool InDuty =>
        Condition[ConditionFlag.BoundByDuty] ||
        Condition[ConditionFlag.BoundByDuty56] ||
        Condition[ConditionFlag.BoundByDuty95];

    public void Dispose()
    {
        Tip.Fonts.Dispose();
        Framework.Update -= Update;
        Pi.UiBuilder.Draw -= windows.Draw;
        Pi.UiBuilder.OpenMainUi -= ToggleHud;
        Pi.UiBuilder.OpenConfigUi -= ToggleSettings;
        if (hasCommand) Commands.RemoveHandler(Command);
        dtr?.Remove();
        windows.RemoveAllWindows();
        settings.Dispose();
        Look.Dispose();
        hud.Dispose();
        Honorific.Dispose();
        Watcher.Dispose();
    }
}
