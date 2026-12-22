using System;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static Pomme.Ui;

namespace Pomme;

/// <summary>
/// Le titre en cours, posé sur l'écran : la pochette collée au coin, le titre et l'artiste à côté, la progression sur
/// toute la largeur, puis trois cases de commande. Les boutons du HUD tiennent dans une case « ⋯ », visible
/// au survol. La hauteur suit le contenu, la largeur se règle avec la poignée en bas à droite.
/// </summary>
internal sealed class HudWindow : Window, IDisposable
{
    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
        ImGuiWindowFlags.NoFocusOnAppearing;

    private const float MinWidth = 250f;
    private const float MaxWidth = 640f;

    private readonly Plugin plugin;
    private Configuration Cfg => plugin.Config;
    private static Vector4 Accent => Tip.Mist;

    private IDisposable? windowStyle;
    private IDisposable? windowColors;

    private readonly HudTools tools = new();
    private float measured; // hauteur du contenu à l'image précédente, sans l'échelle de l'interface
    private bool resetPosition;

    // Pochette : la texture affichée, et celle en cours de chargement pour le titre suivant.
    private IDalamudTextureWrap? cover;
    private Task<IDalamudTextureWrap>? pending;
    private int coverVersion = -1;

    public HudWindow(Plugin plugin) : base("Pomme###PommeHud", BaseFlags)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false; // Échap ne doit pas faire disparaître le HUD
        IsOpen = true;
        Size = new Vector2(320, 150);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose()
    {
        Drop(pending);
        pending = null;
        cover?.Dispose();
        cover = null;
    }

    internal void ResetPosition() => resetPosition = true;

    public override bool DrawConditions()
    {
        if (!Cfg.HudVisible || !Plugin.ClientState.IsLoggedIn || Plugin.HiddenByGame) return false;
        if (Cfg.HideInCombat && Plugin.InCombat) return false;
        if (Cfg.HideInDuty && Plugin.InDuty) return false;
        return !Cfg.HideWhenIdle || plugin.Watcher.Current.HasTrack;
    }

    public override void PreDraw()
    {
        // Au premier affichage, à droite de l'écran, sous l'emplacement du HUD de DailyToDo.
        var viewport = ImGuiHelpers.MainViewport;
        var home = viewport.Pos + new Vector2(viewport.Size.X - 360f * S, viewport.Size.Y * 0.62f);
        ImGui.SetNextWindowPos(home, resetPosition ? ImGuiCond.Always : ImGuiCond.FirstUseEver);
        resetPosition = false;
        tools.ApplyMove();

        Flags = BaseFlags;
        if (Cfg.HudLocked)
        {
            Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
            if (Cfg.HudClickThrough) Flags |= ImGuiWindowFlags.NoInputs;
        }

        // La hauteur est imposée par le contenu : seule la largeur reste libre.
        SizeConstraints = measured > 0f
            ? new WindowSizeConstraints { MinimumSize = new Vector2(MinWidth, measured), MaximumSize = new Vector2(MaxWidth, measured) }
            : new WindowSizeConstraints { MinimumSize = new Vector2(MinWidth, 40f), MaximumSize = new Vector2(MaxWidth, 2000f) };

        var opacity = Math.Clamp(Cfg.HudOpacity, 0f, 1f);
        // Angles droits et filet d'un pixel : le HUD est une petite vitrine carbone posée sur le décor.
        windowStyle = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
                            .Push(ImGuiStyleVar.WindowRounding, Tip.WindowRadius)
                            .Push(ImGuiStyleVar.WindowBorderSize, Cfg.HudBorder ? 1f : 0f)
                            .Push(ImGuiStyleVar.WindowMinSize, new Vector2(40f, 20f) * S)
                            .Push(ImGuiStyleVar.PopupRounding, Tip.WindowRadius);
        windowColors = ImRaii.PushColor(ImGuiCol.WindowBg, WindowBg with { W = opacity })
                             .Push(ImGuiCol.Border, SettingsPanel.HudHighlighted ? Tip.Mark : Tip.Rule)
                             .Push(ImGuiCol.PopupBg, PopupBg)
                             .Push(ImGuiCol.ResizeGrip, Tip.Mist with { W = 0.06f })
                             .Push(ImGuiCol.ResizeGripHovered, Tip.ThumbHover)
                             .Push(ImGuiCol.ResizeGripActive, Tip.ThumbActive);
    }

    public override void PostDraw()
    {
        windowColors?.Dispose();
        windowColors = null;
        windowStyle?.Dispose();
        windowStyle = null;
    }

    /// <summary>Inter normale à la taille choisie : le texte du HUD et de ses infobulles.</summary>
    private IFontHandle? Font() => Tip.Fonts.Get(true, MathF.Round(Math.Clamp(Cfg.FontSize, 12f, 26f)));

    /// <summary>Intensité du contour du texte, réglée par le joueur comme dans BetterChat.</summary>
    private float Outline => Cfg.TextOutline ? Math.Clamp(Cfg.OutlineStrength, 0f, 1f) : 0f;

    /// <summary>Une mesure pensée pour un texte de 13 px, à l'échelle du texte du HUD.</summary>
    private static float U(float value) => Tip.U(value);

    /// <summary>Marge du contenu.</summary>
    private static float Inner => U(12f);

    public override void Draw()
    {
        var np = plugin.Watcher.Current;
        UpdateCover(np);

        var handle = Font();
        using (handle != null ? handle.Push() : null)
        {
            tools.Update();
            var y = Cfg.HudCollapsed ? DrawCollapsed(np) : DrawBody(np);
            DrawTools();
            measured = MathF.Ceiling(y / S);
        }

        // Dessins placés avec SetCursorPos : un élément final valide la mise en page pour ImGui.
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.Dummy(Vector2.One);
    }

    // ------------------------------------------------------------ Pochette

    /// <summary>
    /// La pochette d'un nouveau titre est chargée à part ; l'ancienne reste affichée jusqu'à ce qu'elle soit prête.
    /// </summary>
    private void UpdateCover(NowPlaying np)
    {
        if (np.CoverVersion != coverVersion)
        {
            coverVersion = np.CoverVersion;
            Drop(pending);
            pending = null;
            if (np.Cover is { Length: > 0 } bytes)
                pending = Plugin.Textures.CreateFromImageAsync(bytes, "Pomme");
            else
            {
                cover?.Dispose();
                cover = null;
            }
        }
        if (pending is not { IsCompleted: true }) return;
        if (pending.IsCompletedSuccessfully)
        {
            cover?.Dispose();
            cover = pending.Result;
        }
        else
        {
            Plugin.Log.Debug(pending.Exception, "Pochette impossible à afficher.");
            cover?.Dispose();
            cover = null;
        }
        pending = null;
    }

    /// <summary>Un chargement devenu inutile : sa texture est libérée dès qu'elle arrive.</summary>
    private static void Drop(Task<IDalamudTextureWrap>? task) =>
        task?.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) t.Result.Dispose();
        }, TaskScheduler.Default);

    // ------------------------------------------------------------ Boutons du HUD

    /// <summary>Le contour du HUD occupe un pixel sur chaque bord : le contenu commence juste à l'intérieur.</summary>
    private float Edge => Cfg.HudBorder ? 1f : 0f;

    /// <summary>Même taille d'icône que dans l'en-tête des autres plugins.</summary>
    private static float IconPx => Tip.HeaderIconPx;

    /// <summary>La case « ⋯ » et son menu, dans le coin en haut à droite.</summary>
    private void DrawTools() =>
        tools.Draw(Edge, Cfg.HudCollapsed, Cfg.HudLocked,
            () => { Cfg.HudCollapsed = !Cfg.HudCollapsed; plugin.Save(); },
            () => { Cfg.HudLocked = !Cfg.HudLocked; plugin.Save(); },
            plugin.ToggleHud, plugin.ToggleSettings);

    // ------------------------------------------------------------ Contenu

    /// <summary>HUD replié : une seule ligne avec le titre écouté.</summary>
    private float DrawCollapsed(NowPlaying np)
    {
        var width = ImGui.GetWindowSize().X;
        var h = HudTools.Bar;
        var reserve = tools.Reserve(Edge, Edge);
        var text = np.HasTrack ? Plugin.Line(np) : Message(np);
        DrawLine(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), Inner, Edge + MathF.Round(h / 2f - CapMiddle()), width - reserve - Inner * 2f,
                 text, np.HasTrack ? TextMain : TextDim, Outline);
        return Edge * 2f + h;
    }

    private float DrawBody(NowPlaying np)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var outline = Outline;
        var b = Edge;

        // Pochette carrée, collée au coin : elle donne sa hauteur à la première rangée.
        var art = MathF.Round(U(64f) * Math.Clamp(Cfg.CoverScale, 60f, 200f) / 100f);
        var artMin = origin + new Vector2(b, b);
        var artMax = artMin + new Vector2(art, art);
        if (np.HasTrack && cover != null)
        {
            if (Tip.Soft)
                drawList.AddImageRounded(cover.Handle, artMin, artMax, Vector2.Zero, Vector2.One, Col(Vector4.One), Tip.WindowRadius - 1f, Tip.Corners(artMin, artMax));
            else
                drawList.AddImage(cover.Handle, artMin, artMax);
        }
        else
        {
            if (Tip.Soft)
                EmptyCover(drawList, artMin, artMax);
            else
                drawList.AddRectFilled(artMin, artMax, Col(InputBg));
            DrawIcon(drawList, FontAwesomeIcon.Music, (artMin + artMax) / 2f, Tip.Soft ? TextMain : TextDim, MathF.Round(art * 0.36f));
        }

        // Titre, puis artiste et album sur une ligne, centrés en hauteur sur la pochette.
        var textX = b + art + U(13f);
        var textW = width - textX - Inner;
        if (!np.HasTrack)
        {
            var my = b + MathF.Round(art / 2f - CapMiddle());
            DrawLine(drawList, origin, textX, my, textW - tools.Reserve(my, b), Message(np), TextDim, outline);
            return b * 2f + art;
        }

        var second = np.Artist;
        if (Cfg.ShowAlbum && np.Album.Length > 0)
            second = second.Length > 0 ? $"{second} · {np.Album}" : np.Album;
        var gap = U(2f);
        var blockH = second.Length > 0 ? lineH * 2f + gap : lineH;
        var ty = b + MathF.Round(MathF.Max(0f, (art - blockH) / 2f));
        DrawLine(drawList, origin, textX, ty, textW - tools.Reserve(ty, b), np.Title.Length > 0 ? np.Title : "Sans titre", TextMain, outline);
        if (second.Length > 0)
            DrawLine(drawList, origin, textX, ty + lineH + gap, textW - tools.Reserve(ty + lineH + gap, b), second, TextDim, outline, true);

        var y = b + art;
        if (Cfg.ShowProgress && np.Duration > TimeSpan.Zero)
            y = DrawProgress(np, np.PositionNow(DateTime.UtcNow), y, width);
        else if (Cfg.ShowControls)
        {
            drawList.AddRectFilled(origin + new Vector2(b, y), origin + new Vector2(width - b, y + 1f), Col(Tip.Rule));
            y += 1f;
        }

        if (Cfg.ShowControls)
            y = DrawControls(np, y, width);
        return y + b;
    }

    // Sans pochette, un dégradé violet, dessiné ligne par ligne pour suivre l'arrondi du coin.
    private static readonly Vector4[] CoverShades =
    {
        new(0.64f, 0.40f, 1f, 1f), new(0.48f, 0.31f, 0.96f, 1f), new(0.32f, 0.19f, 0.72f, 1f), new(0.05f, 0.03f, 0.13f, 1f),
    };

    private static void EmptyCover(ImDrawListPtr drawList, Vector2 min, Vector2 max)
    {
        var corners = Tip.Corners(min, max);
        var radius = Tip.WindowRadius - 1f;
        var height = max.Y - min.Y;
        for (var line = 0f; line < height; line++)
        {
            var place = line / height * (CoverShades.Length - 1);
            var index = Math.Min((int)place, CoverShades.Length - 2);
            var color = Vector4.Lerp(CoverShades[index], CoverShades[index + 1], place - index);
            var fromTop = (corners & ImDrawFlags.RoundCornersTopLeft) != 0 ? radius - line - 0.5f : 0f;
            var fromBottom = (corners & ImDrawFlags.RoundCornersBottomLeft) != 0 ? radius - (height - line - 0.5f) : 0f;
            var depth = Math.Clamp(MathF.Max(fromTop, fromBottom), 0f, radius);
            var cut = radius - MathF.Sqrt(radius * radius - depth * depth);
            drawList.AddRectFilled(new Vector2(min.X + cut, min.Y + line), new Vector2(max.X, MathF.Min(min.Y + line + 1f, max.Y)), Col(color));
        }
    }

    private static void DrawLine(ImDrawListPtr drawList, Vector2 origin, float x, float y, float width, string text, Vector4 color, float outline, bool light = false)
    {
        using var font = light ? Tip.Fonts.Push(false, ImGui.GetFontSize()) : null;
        var shown = Fit(text, width);
        Text(drawList, origin + new Vector2(x - InkLeft(shown), y), color, shown, outline);
    }

    /// <summary>
    /// Barre de progression, d'un bord à l'autre du HUD. Au survol, une infobulle donne les temps ; un clic déplace la
    /// lecture si le lecteur l'accepte.
    /// </summary>
    private float DrawProgress(NowPlaying np, TimeSpan position, float y, float width)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var b = Edge;
        var barW = width - b * 2f;
        var h = MathF.Max(3f, U(3f));
        var reach = U(5f);

        // La zone cliquable déborde vers le haut seulement : dessous, ce sont les commandes.
        ImGui.SetCursorPos(new Vector2(b, y - reach));
        var clicked = ImGui.InvisibleButton("##progression", new Vector2(barW, h + reach));
        var hovered = ImGui.IsItemHovered();
        var min = origin + new Vector2(b, y);
        var max = min + new Vector2(barW, h);
        var progress = (float)Math.Clamp(position.TotalSeconds / np.Duration.TotalSeconds, 0d, 1d);
        drawList.AddRectFilled(min, max, Col(Tip.Rule));
        if (progress > 0f)
            drawList.AddRectFilled(min, new Vector2(MathF.Max(min.X + 1f, MathF.Round(min.X + barW * progress)), max.Y), Col(Tip.Gauge));

        if (hovered)
        {
            var shown = position;
            if (np.CanSeek)
            {
                // Repère de la position visée : un trait vertical.
                var mouse = Math.Clamp((ImGui.GetMousePos().X - min.X) / barW, 0f, 1f);
                shown = TimeSpan.FromSeconds(np.Duration.TotalSeconds * mouse);
                var mx = MathF.Round(min.X + barW * mouse);
                drawList.AddRectFilled(new Vector2(mx - 1f, min.Y - U(3f)), new Vector2(mx + 1f, max.Y), Col(TextMain));
                if (clicked) plugin.Watcher.Send(MediaCommand.Seek, shown);
            }
            Tip.Show($"{TrackText.Clock(shown)} / {TrackText.Clock(np.Duration)}");
        }
        return y + h;
    }

    /// <summary>Précédent, lecture et suivant : trois cases égales sur toute la largeur, celle du milieu inversée.</summary>
    private float DrawControls(NowPlaying np, float y, float width)
    {
        var b = Edge;
        var h = U(34f);
        var inner = width - b * 2f;
        var x1 = b + MathF.Round(inner / 3f);
        var x2 = b + MathF.Round(inner * 2f / 3f);
        using (ImRaii.Disabled(!np.CanPrevious))
            if (Control("##precedent", FontAwesomeIcon.StepBackward, b, x1, y, h, false))
                plugin.Watcher.Send(MediaCommand.Previous);
        using (ImRaii.Disabled(!np.CanToggle))
            if (Control("##lecture", np.State == PlayState.Playing ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, x1, x2, y, h, true))
                plugin.Watcher.Send(MediaCommand.Toggle);
        using (ImRaii.Disabled(!np.CanNext))
            if (Control("##suivant", FontAwesomeIcon.StepForward, x2, width - b, y, h, false))
                plugin.Watcher.Send(MediaCommand.Next);
        return y + h;
    }

    /// <summary>Une case de commande : icône claire, voile au survol ; la commande principale est pleine, icône sombre.</summary>
    private static bool Control(string id, FontAwesomeIcon icon, float left, float right, float y, float height, bool main)
    {
        ImGui.SetCursorPos(new Vector2(left, y));
        var min = ImGui.GetCursorScreenPos();
        var size = new Vector2(right - left, height);
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        if (main)
        {
            // Avec des formes douces, un bouton au milieu de la case plutôt qu'une case pleine.
            var half = Tip.Soft ? new Vector2(MathF.Round(MathF.Min(size.X, size.Y * 1.7f) / 2f), size.Y / 2f) : size / 2f;
            var middle = min + size / 2f;
            var from = Tip.Soft ? new Vector2(MathF.Round(middle.X) - half.X, min.Y) : min;
            Tip.Cell(drawList, from, Tip.Soft ? from + half * 2f : min + size, hovered ? Vector4.Lerp(Tip.Mist, Tip.Carbon, 0.12f) : Tip.Mist);
        }
        else if (hovered)
            Tip.Cell(drawList, min, min + size, Hover);
        DrawIcon(drawList, icon, min + size / 2f, main ? Tip.Carbon : TextMain, IconPx);
        return clicked;
    }

    private string Message(NowPlaying np) => np.State switch
    {
        PlayState.Unavailable => "Lecture introuvable sur ce système",
        PlayState.Stopped => "Aucun titre en cours",
        _ => Cfg.AppleOnly ? "Apple Music n'est pas ouvert" : "Aucun lecteur ouvert",
    };
}
