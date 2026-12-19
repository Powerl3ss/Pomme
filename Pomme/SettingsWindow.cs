using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static Pomme.Ui;

namespace Pomme;

/// <summary>Roue flottante et éditeur de la rubrique sélectionnée, comme dans DailyToDo.</summary>
internal sealed class SettingsWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private Configuration Cfg => plugin.Config;
    private Vector4 Accent => Cfg.AccentColor with { W = 1f };

    private readonly Powerl3ss.Settings.SettingsDial dial = new(Plugin.Pi.UiBuilder.FontAtlas,
        (FontAwesomeIcon.Music, "Lecture"), (FontAwesomeIcon.Desktop, "Position"),
        (FontAwesomeIcon.Eye, "Visibilité"), (FontAwesomeIcon.Palette, "Apparence"));
    private int section;

    private IDisposable? windowStyle;
    private IDisposable? windowColors;

    public SettingsWindow(Plugin plugin) : base("Pomme | Réglages###PommeSettings")
    {
        this.plugin = plugin;
        SizeCondition = ImGuiCond.Always;
    }

    // Filet de sécurité : une modification dont la fin n'a pas été vue (sélecteur de couleur) est écrite à la fermeture.
    public override void OnClose() { dial.Reset(); plugin.Save(); }

    public void Dispose() => dial.Dispose();

    public override void PreDraw()
    {
        Size = new Vector2(Powerl3ss.Settings.SettingsDial.Diameter(S));
        Flags = dial.Prepare(S);
        windowStyle = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 12f * S)
                            .Push(ImGuiStyleVar.WindowPadding, Vector2.Zero)
                            .Push(ImGuiStyleVar.FrameRounding, 7f * S)
                            .Push(ImGuiStyleVar.GrabRounding, 7f * S)
                            .Push(ImGuiStyleVar.PopupRounding, 8f * S)
                            .Push(ImGuiStyleVar.FramePadding, new Vector2(9f, 5f) * S)
                            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 8f) * S)
                            .Push(ImGuiStyleVar.ScrollbarSize, 8f * S);
        windowColors = ImRaii.PushColor(ImGuiCol.WindowBg, WindowBg with { W = 0.97f })
                             .Push(ImGuiCol.TitleBg, WindowBg)
                             .Push(ImGuiCol.TitleBgActive, PanelBg)
                             .Push(ImGuiCol.TitleBgCollapsed, WindowBg)
                             .Push(ImGuiCol.Border, Line)
                             .Push(ImGuiCol.Separator, Line)
                             .Push(ImGuiCol.ChildBg, Vector4.Zero)
                             .Push(ImGuiCol.PopupBg, PopupBg)
                             .Push(ImGuiCol.Text, TextMain)
                             .Push(ImGuiCol.TextDisabled, TextDim)
                             .Push(ImGuiCol.FrameBg, InputBg)
                             .Push(ImGuiCol.FrameBgHovered, InputBgHover)
                             .Push(ImGuiCol.FrameBgActive, Accent with { W = 0.30f })
                             .Push(ImGuiCol.Button, InputBg)
                             .Push(ImGuiCol.ButtonHovered, InputBgHover)
                             .Push(ImGuiCol.ButtonActive, Accent with { W = 0.35f })
                             .Push(ImGuiCol.Header, Accent with { W = 0.20f })
                             .Push(ImGuiCol.HeaderHovered, Accent with { W = 0.30f })
                             .Push(ImGuiCol.HeaderActive, Accent with { W = 0.40f })
                             .Push(ImGuiCol.CheckMark, Accent)
                             .Push(ImGuiCol.SliderGrab, Accent)
                             .Push(ImGuiCol.SliderGrabActive, Vector4.Lerp(Accent, Vector4.One, 0.2f))
                             .Push(ImGuiCol.ScrollbarBg, Vector4.Zero)
                             .Push(ImGuiCol.ScrollbarGrab, new Vector4(1f, 1f, 1f, 0.14f))
                             .Push(ImGuiCol.ScrollbarGrabHovered, new Vector4(1f, 1f, 1f, 0.24f))
                             .Push(ImGuiCol.ScrollbarGrabActive, Accent with { W = 0.6f });
    }

    public override void PostDraw()
    {
        windowColors?.Dispose();
        windowColors = null;
        windowStyle?.Dispose();
        windowStyle = null;
    }

    public override void Draw()
    {
        if (!dial.Draw("Pomme", section, S, Accent, i => section = i, DrawSection))
            IsOpen = false;
    }

    private void DrawSection()
    {
        ImGui.SetCursorPos(new Vector2(14f, 6f) * S);
        using var content = ImRaii.Child($"##section{section}", new Vector2(-14f * S, -6f * S), false);
        if (!content.Success) return;
        switch (section)
        {
            case 0: Playback(); break;
            case 1: Placement(); break;
            case 2: Visibility(); break;
            case 3: Appearance(); break;
        }
    }

    // ------------------------------------------------------------ Lecture

    private void Playback()
    {
        var np = plugin.Watcher.Current;
        Section("En ce moment");
        ImGui.PushTextWrapPos(0f);
        switch (np.State)
        {
            case PlayState.Unavailable:
                ImGui.TextColored(Danger, "Les contrôles multimédias de Windows ne répondent pas.");
                ImGui.TextColored(TextDim, "Pomme lit le titre là où Windows l'affiche (touches multimédia, panneau du volume). Sous Wine, macOS ou Linux, ce panneau n'existe pas.");
                break;
            case PlayState.NoPlayer:
                ImGui.TextUnformatted(Cfg.AppleOnly ? "Apple Music n'est pas détecté." : "Aucun lecteur détecté.");
                ImGui.TextColored(TextDim, Cfg.AppleOnly
                    ? "Ouvrir l'application Apple Music pour Windows (ou iTunes) et lancer un titre."
                    : "Lancer un titre dans n'importe quel lecteur compatible avec les touches multimédia.");
                break;
            case PlayState.Stopped:
                ImGui.TextUnformatted($"{np.Source} est ouvert, sans titre en cours.");
                break;
            default:
                ImGui.TextColored(Accent, np.State == PlayState.Playing ? $"En lecture dans {np.Source}" : $"En pause dans {np.Source}");
                ImGui.TextUnformatted(Plugin.Line(np));
                if (np.Album.Length > 0) ImGui.TextColored(TextDim, np.Album);
                break;
        }
        ImGui.PopTextWrapPos();

        Section("Source");
        Toggle("Suivre uniquement Apple Music",
               "Désactivé, Pomme suit le lecteur que Windows met en avant : Spotify, un navigateur, le lecteur multimédia…",
               Cfg.AppleOnly, v =>
               {
                   Cfg.AppleOnly = v;
                   plugin.Watcher.Refresh();
               });

        Section("Annonces");
        Toggle("Annoncer chaque nouveau titre dans le chat", "Une ligne « Titre · Artiste » visible de soi seul, au début de chaque titre.",
               Cfg.AnnounceInChat, v => Cfg.AnnounceInChat = v);
        Toggle("Afficher le titre dans la barre d'infos du serveur", "En haut à droite de l'écran, à côté de l'heure.",
               Cfg.ShowInDtr, v => Cfg.ShowInDtr = v);

        Section("Titre du personnage");
        Toggle("Afficher la musique dans le titre (Honorific)",
               "Le morceau en cours remplace le titre du personnage tant qu'il joue, puis le titre habituel revient.",
               Cfg.HonorificTitle, v => Cfg.HonorificTitle = v);
        using (ImRaii.Disabled(!Cfg.HonorificTitle))
        {
            Toggle("Ajouter l'artiste", "« Titre · Artiste » quand les deux tiennent en 32 caractères, la limite de Honorific. Sinon le titre seul.",
                   Cfg.HonorificArtist, v => Cfg.HonorificArtist = v);
            Toggle("Placer le titre au-dessus du nom", "Désactivé, il s'affiche sous le nom.", Cfg.HonorificAbove, v => Cfg.HonorificAbove = v);
            Toggle("Garder le titre pendant la pause", "Désactivé, le titre habituel revient dès la pause.",
                   Cfg.HonorificKeepOnPause, v => Cfg.HonorificKeepOnPause = v);
            Toggle("Colorer le titre", null, Cfg.HonorificColored, v => Cfg.HonorificColored = v);
            using (ImRaii.Disabled(!Cfg.HonorificColored))
            {
                var tint = Cfg.HonorificColor;
                if (ImGui.ColorEdit3("##couleurTitre", ref tint, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
                    Cfg.HonorificColor = tint;
                if (ImGui.IsItemDeactivatedAfterEdit())
                    plugin.Save();
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("Couleur du titre");
                ImGui.SameLine();
                if (Button("##couleurAccent", "Reprendre la couleur d'accent", Accent))
                {
                    Cfg.HonorificColor = new Vector3(Accent.X, Accent.Y, Accent.Z);
                    plugin.Save();
                }
            }
            HonorificHalo();
            ImGui.PushTextWrapPos(0f);
            var bridge = plugin.Honorific;
            if (!bridge.Found)
                ImGui.TextColored(Danger, "Honorific n'est pas détecté : l'installer et l'activer depuis /xlplugins.");
            else if (bridge.Current.Length > 0)
                ImGui.TextColored(TextDim, $"Titre affiché : « {bridge.Current} »");
            ImGui.TextColored(TextDim, "Les autres joueurs le voient seulement s'ils ont Honorific et un plugin de synchronisation en commun.");
            ImGui.PopTextWrapPos();
        }

        ImGui.Spacing();
        ImGui.PushTextWrapPos(0f);
        ImGui.TextColored(TextDim, "Commandes : /pomme pause, /pomme suivant et /pomme precedent, utilisables dans une macro.");
        ImGui.PopTextWrapPos();
    }

    /// <summary>Animation et dégradé du halo du titre, avec un aperçu animé comme en jeu.</summary>
    private void HonorificHalo()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Animation du halo");
        ImGui.SameLine(0f, 10f * S);
        ImGui.SetNextItemWidth(150f * S);
        var animation = Math.Clamp(Cfg.HonorificAnimation, 0, HonorificStyles.Animations.Length - 1);
        if (ImGui.Combo("##animationHalo", ref animation, HonorificStyles.Animations, HonorificStyles.Animations.Length))
        {
            Cfg.HonorificAnimation = animation;
            plugin.Save();
        }

        if (animation > 0)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Dégradé");
            ImGui.SameLine(0f, 10f * S);
            ImGui.SetNextItemWidth(200f * S);
            var choice = Math.Clamp(Cfg.HonorificGradient, -1, HonorificStyles.Sets.Length - 1) + 1;
            if (ImGui.Combo("##degrade", ref choice, HonorificStyles.Labels, HonorificStyles.Labels.Length))
            {
                Cfg.HonorificGradient = choice - 1;
                plugin.Save();
            }
            if (Cfg.HonorificGradient == -1)
            {
                var first = Cfg.HonorificGlowA;
                if (ImGui.ColorEdit3("##haloA", ref first, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
                    Cfg.HonorificGlowA = first;
                if (ImGui.IsItemDeactivatedAfterEdit()) plugin.Save();
                ImGui.SameLine();
                var second = Cfg.HonorificGlowB;
                if (ImGui.ColorEdit3("##haloB", ref second, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel))
                    Cfg.HonorificGlowB = second;
                if (ImGui.IsItemDeactivatedAfterEdit()) plugin.Save();
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted("Couleurs du dégradé");
            }
        }

        HonorificPreview(animation);
    }

    /// <summary>Le titre tel qu'Honorific le dessine : lettres dans la couleur du titre, halo coloré autour.</summary>
    private void HonorificPreview(int animation)
    {
        var np = plugin.Watcher.Current;
        var text = np.HasTrack ? HonorificBridge.Title(np, Cfg.HonorificArtist) : "Titre du morceau · Artiste";
        var size = ImGui.CalcTextSize(text);
        var pad = new Vector2(12f, 8f) * S;
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(MathF.Min(ImGui.GetContentRegionAvail().X, MathF.Max(size.X + pad.X * 2f, 120f * S)), size.Y + pad.Y * 2f);
        ImGui.Dummy(max - min);
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, Col(new Vector4(0.03f, 0.035f, 0.05f, 1f)), 7f * S);
        drawList.AddRect(min, max, Col(Line), 7f * S);

        var letters = Cfg.HonorificColored ? new Vector4(Cfg.HonorificColor, 1f) : new Vector4(0.96f, 0.96f, 0.93f, 1f);
        var glowDefault = new Vector4(0.10f, 0.10f, 0.12f, 1f);
        var ms = ImGui.GetTime() * 1000d;
        var x = min.X + pad.X;
        var y = MathF.Round(min.Y + pad.Y);
        var o = MathF.Max(1f, MathF.Round(S));
        drawList.PushClipRect(min, max, true);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i].ToString();
            var glow = animation > 0
                ? new Vector4(HonorificStyles.Glow(Cfg.HonorificGradient, Cfg.HonorificGlowA, Cfg.HonorificGlowB, animation, i, text.Length, ms), 1f)
                : glowDefault;
            var pos = new Vector2(MathF.Round(x), y);
            var edge = Col(glow);
            for (var dx = -1; dx <= 1; dx++)
                for (var dy = -1; dy <= 1; dy++)
                    if (dx != 0 || dy != 0)
                        drawList.AddText(pos + new Vector2(dx, dy) * o, edge, c);
            drawList.AddText(pos, Col(letters), c);
            x += ImGui.CalcTextSize(c).X;
        }
        drawList.PopClipRect();
        if (ImGui.IsItemHovered())
            Tip.Show("Aperçu : en jeu, Honorific dessine le titre avec la police du jeu.");
    }

    // ------------------------------------------------------------ Position

    private void Placement()
    {
        Section("HUD");
        Toggle("Afficher le HUD", "Aussi avec /pomme ou l'œil barré du HUD.", Cfg.HudVisible, v => Cfg.HudVisible = v);
        Toggle("Verrouiller la position", "Le HUD ne se déplace plus et ne change plus de largeur. Aussi avec la punaise du HUD.",
               Cfg.HudLocked, v => Cfg.HudLocked = v);
        using (ImRaii.Disabled(!Cfg.HudLocked))
            Toggle("Laisser passer les clics", "Une fois verrouillé, le HUD ignore la souris. Déverrouillage ici ou avec /pomme lock.",
                   Cfg.HudClickThrough, v => Cfg.HudClickThrough = v);
        Toggle("Replier le HUD", "Seul l'en-tête reste, avec le titre écouté. Aussi avec le chevron du HUD.",
               Cfg.HudCollapsed, v => Cfg.HudCollapsed = v);
        if (Button("##replacer", "Replacer le HUD", Accent)) plugin.ResetHudPosition();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("S'il a disparu hors de l'écran.");
    }

    // ------------------------------------------------------------ Visibilité

    private void Visibility()
    {
        Section("Contenu");
        Toggle("Afficher l'état dans l'en-tête", "La pastille « Lecture » ou « Pause » à côté du titre du HUD.",
               Cfg.ShowStatus, v => Cfg.ShowStatus = v);
        Toggle("Afficher l'album", null, Cfg.ShowAlbum, v => Cfg.ShowAlbum = v);
        Toggle("Afficher la progression", "La barre et les temps. Un clic sur la barre avance ou recule, si le lecteur l'accepte.",
               Cfg.ShowProgress, v => Cfg.ShowProgress = v);
        Toggle("Afficher les commandes", "Titre précédent, lecture ou pause, titre suivant.", Cfg.ShowControls, v => Cfg.ShowControls = v);

        Section("Masquer le HUD");
        Toggle("Sans musique", "Quand aucun titre n'est en lecture ni en pause.", Cfg.HideWhenIdle, v => Cfg.HideWhenIdle = v);
        Toggle("En combat", null, Cfg.HideInCombat, v => Cfg.HideInCombat = v);
        Toggle("En instance", "Donjons, raids, défis et autres contenus instanciés.", Cfg.HideInDuty, v => Cfg.HideInDuty = v);
        ImGui.PushTextWrapPos(0f);
        ImGui.TextColored(TextDim, "Le HUD s'efface aussi pendant les cinématiques et les chargements.");
        ImGui.PopTextWrapPos();
    }

    // ------------------------------------------------------------ Apparence

    private void Appearance()
    {
        Section("Apparence");
        Slider("Opacité du fond", "0 = fond complètement retiré.", Cfg.HudOpacity, 0f, 1f, "%.2f", v => Cfg.HudOpacity = v);
        Slider("Taille du texte", null, Cfg.FontSize, 12f, 26f, "%.0f px", v => Cfg.FontSize = MathF.Round(v));
        Slider("Taille de la pochette", null, Cfg.CoverScale, 60f, 200f, "%.0f %%", v => Cfg.CoverScale = MathF.Round(v / 5f) * 5f);
        Slider("Taille des icônes", "En-tête et commandes de lecture.", Cfg.IconScale, 60f, 160f, "%.0f %%",
               v => Cfg.IconScale = MathF.Round(v / 5f) * 5f);
        Toggle("Contour du HUD", "Un fin liseré clair autour du HUD, comme pour le chat de BetterChat.", Cfg.HudBorder, v => Cfg.HudBorder = v);
        Toggle("Contour sombre autour du texte", "Garde le texte lisible sur le décor quand le fond est transparent.",
               Cfg.TextOutline, v => Cfg.TextOutline = v);
        using (ImRaii.Disabled(!Cfg.TextOutline))
            Slider("Intensité du contour", null, Cfg.OutlineStrength, 0.1f, 1f, "%.2f", v => Cfg.OutlineStrength = v);
        var color = Cfg.AccentColor;
        if (ImGui.ColorEdit4("##accent", ref color, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.NoAlpha))
            Cfg.AccentColor = color with { W = 1f };
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.Save();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Couleur d'accent");

        ImGui.Spacing();
        if (Button("##defaut", "Rétablir l'affichage par défaut", Accent))
        {
            var d = new Configuration();
            Cfg.HudOpacity = d.HudOpacity;
            Cfg.FontSize = d.FontSize;
            Cfg.CoverScale = d.CoverScale;
            Cfg.IconScale = d.IconScale;
            Cfg.TextOutline = d.TextOutline;
            Cfg.OutlineStrength = d.OutlineStrength;
            Cfg.HudBorder = d.HudBorder;
            Cfg.AccentColor = d.AccentColor;
            Cfg.ShowStatus = d.ShowStatus;
            Cfg.ShowAlbum = d.ShowAlbum;
            Cfg.ShowProgress = d.ShowProgress;
            Cfg.ShowControls = d.ShowControls;
            plugin.Save();
        }
    }

    // ------------------------------------------------------------ Petits blocs

    private void Section(string text)
    {
        ImGui.Spacing();
        ImGui.TextColored(Accent, text.ToUpperInvariant());
        ImGui.Separator();
    }

    private void Toggle(string label, string? description, bool value, Action<bool> setter)
    {
        var v = value;
        if (Switch($"##{label}", ref v, Accent))
        {
            setter(v);
            plugin.Save();
        }
        ImGui.SameLine(0f, 10f * S);
        ImGui.BeginGroup();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (description != null)
        {
            ImGui.PushTextWrapPos(0f);
            ImGui.TextColored(TextDim, description);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndGroup();
    }

    private void Slider(string label, string? description, float value, float min, float max, string format, Action<float> setter)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (description != null)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(description);
        }
        var v = value;
        ImGui.SetNextItemWidth(-1);
        // Le HUD suit le curseur en direct ; le fichier n'est écrit qu'une fois le curseur relâché.
        if (ImGui.SliderFloat($"##{label}", ref v, min, max, format))
            setter(v);
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.Save();
    }
}
