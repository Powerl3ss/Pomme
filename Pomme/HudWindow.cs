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
/// Le titre en cours, posé sur l'écran au même style que le HUD de DailyToDo : un en-tête qui sert de poignée,
/// puis un panneau avec la pochette, le titre, la progression et les commandes. La hauteur suit le contenu,
/// la largeur se règle avec la poignée en bas à droite.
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
    private Vector4 Accent => Cfg.AccentColor with { W = 1f };

    private IFontHandle? font;
    private float fontPx;
    private IDisposable? windowStyle;
    private IDisposable? windowColors;

    private float measured; // hauteur du contenu à l'image précédente, sans l'échelle de l'interface
    private float panelBottom; // bas du panneau à l'image précédente, pour dessiner son fond avant son contenu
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
        font?.Dispose();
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
        windowStyle = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero)
                            .Push(ImGuiStyleVar.WindowRounding, 12f * S)
                            .Push(ImGuiStyleVar.WindowBorderSize, Cfg.HudBorder ? 1f : 0f)
                            .Push(ImGuiStyleVar.WindowMinSize, new Vector2(40f, 20f) * S)
                            .Push(ImGuiStyleVar.PopupRounding, 8f * S);
        windowColors = ImRaii.PushColor(ImGuiCol.WindowBg, WindowBg with { W = opacity })
                             .Push(ImGuiCol.Border, new Vector4(1f, 1f, 1f, 0.12f))
                             .Push(ImGuiCol.PopupBg, PopupBg)
                             .Push(ImGuiCol.ResizeGrip, new Vector4(1f, 1f, 1f, 0.06f))
                             .Push(ImGuiCol.ResizeGripHovered, Accent with { W = 0.5f })
                             .Push(ImGuiCol.ResizeGripActive, Accent with { W = 0.8f });
    }

    public override void PostDraw()
    {
        windowColors?.Dispose();
        windowColors = null;
        windowStyle?.Dispose();
        windowStyle = null;
    }

    private IFontHandle? Font()
    {
        var px = MathF.Round(Math.Clamp(Cfg.FontSize, 12f, 26f));
        if (font == null || Math.Abs(px - fontPx) > 0.1f)
        {
            font?.Dispose();
            fontPx = px;
            font = Plugin.Pi.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(px)));
        }
        return font.Available ? font : null;
    }

    /// <summary>Taille des icônes réglée par le joueur, de 60 à 160 % de leur taille native.</summary>
    private float IconScale => Math.Clamp(Cfg.IconScale, 60f, 160f) / 100f;

    /// <summary>Intensité du contour du texte, réglée par le joueur comme dans BetterChat.</summary>
    private float Outline => Cfg.TextOutline ? Math.Clamp(Cfg.OutlineStrength, 0f, 1f) : 0f;

    /// <summary>Marge de la fenêtre : titre de l'en-tête, icônes de droite et bords du panneau.</summary>
    private static float Edge => 10f * S;

    /// <summary>Marge du contenu dans le panneau.</summary>
    private static float Inner => Edge + 8f * S;

    public override void Draw()
    {
        var np = plugin.Watcher.Current;
        UpdateCover(np);

        // La fenêtre n'a pas de marges, mais ses infobulles en ont besoin.
        using var popupPadding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f) * S);

        var handle = Font();
        using (handle != null ? handle.Push() : null)
        {
            var y = DrawHeader(np);
            if (!Cfg.HudCollapsed)
                y = DrawBody(np, y);
            else
                panelBottom = 0f;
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

    // ------------------------------------------------------------ En-tête

    private float DrawHeader(NowPlaying np)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        // Mêmes mesures que DailyToDo et BetterChat : boutons d'une ligne plus 8 px, 2 px entre deux boutons,
        // en-tête de 6 px plus haut que les boutons.
        var iconPx = MathF.Round(NativeIconPx() * IconScale);
        var button = MathF.Round(lineH * MathF.Max(1f, IconScale) + 8f * S);
        var buttonGap = 2f * S;
        var headerH = MathF.Round(MathF.Max(lineH + 14f * S, button + 6f * S));

        // Axe de l'en-tête : le centre visuel du titre. Pastille et boutons se centrent dessus.
        var textLocal = MathF.Floor((headerH - lineH) / 2f);
        var axis = textLocal + CapMiddle();

        // De droite à gauche : réglages, masquer, verrou, repli.
        var buttonY = MathF.Round(axis - button / 2f);
        var x = MathF.Round(width - Edge - IconInkWidth(FontAwesomeIcon.Cog, iconPx) / 2f - button / 2f);
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##reglages", FontAwesomeIcon.Cog, button, Accent, brightIdle: Cfg.TextOutline, px: iconPx, tip: "Réglages"))
            plugin.ToggleSettings();
        x -= button + buttonGap;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##masquer", FontAwesomeIcon.EyeSlash, button, Accent, brightIdle: Cfg.TextOutline, px: iconPx, tip: "Masquer le HUD"))
            plugin.ToggleHud();
        x -= button + buttonGap;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##verrou", FontAwesomeIcon.Thumbtack, button, Accent, Cfg.HudLocked, brightIdle: Cfg.TextOutline, px: iconPx,
                       tip: Cfg.HudLocked ? "Déverrouiller la position" : "Verrouiller la position"))
        {
            Cfg.HudLocked = !Cfg.HudLocked;
            plugin.Save();
        }
        x -= button + buttonGap;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##repli", Cfg.HudCollapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp, button, Accent,
                       brightIdle: Cfg.TextOutline, px: iconPx, tip: Cfg.HudCollapsed ? "Déplier" : "Replier"))
        {
            Cfg.HudCollapsed = !Cfg.HudCollapsed;
            plugin.Save();
        }

        // Pastille d'état à gauche. Replié, l'en-tête donne directement le titre écouté, avant la pastille.
        // L'espace libre de l'en-tête sert à déplacer le HUD.
        var right = origin.X + x - 6f * S;
        var textY = origin.Y + textLocal;
        drawList.PushClipRect(origin, new Vector2(right, origin.Y + headerH), true);
        var titleX = origin.X + Inner; // le titre commence là où commence le contenu du panneau, comme dans BetterChat
        var showPill = Cfg.ShowStatus && np.HasTrack;
        var pillLabel = np.State == PlayState.Playing ? "Lecture" : "Pause";
        var dot = MathF.Max(2f, MathF.Round(3f * S));
        var padX = MathF.Round(7f * S);
        var pillW = showPill ? padX + dot * 2f + 5f * S + ImGui.CalcTextSize(pillLabel).X + padX : 0f;

        // Plus de titre fixe : replié, l'en-tête donne seulement le titre écouté, sinon il ne montre que la pastille.
        var title = Cfg.HudCollapsed && np.HasTrack ? Plugin.Line(np) : "";
        if (title.Length > 0)
        {
            var room = right - titleX - (showPill ? pillW + 8f * S : 0f);
            title = Fit(title, MathF.Max(20f * S, room));
            Text(drawList, new Vector2(titleX - InkLeft(title), textY), TextMain, title, Outline);
        }

        if (showPill)
        {
            var pillH = MathF.Round(lineH + 2f * S);
            var pillX = title.Length > 0 ? titleX + ImGui.CalcTextSize(title).X + 8f * S : titleX;
            var pillMin = new Vector2(MathF.Round(pillX), MathF.Round(origin.Y + axis - pillH / 2f));
            var pillMax = pillMin + new Vector2(pillW, pillH);
            var dotColor = np.State == PlayState.Playing ? Accent : TextDim;
            drawList.AddRectFilled(pillMin, pillMax, Col(new Vector4(1f, 1f, 1f, 0.07f)), pillH / 2f);
            drawList.AddRect(pillMin, pillMax, Col(new Vector4(1f, 1f, 1f, 0.10f)), pillH / 2f, ImDrawFlags.None, 1f);
            drawList.AddCircleFilled(new Vector2(pillMin.X + padX + dot, MathF.Round(origin.Y + axis)), dot, Col(dotColor), 16);
            var labelX = pillMin.X + padX + dot * 2f + 5f * S;
            Text(drawList, new Vector2(labelX - InkLeft(pillLabel), textY), TextDim, pillLabel, Outline);
        }
        drawList.PopClipRect();

        if (Cfg.HudCollapsed && np.HasTrack && ImGui.IsWindowHovered() &&
            ImGui.IsMouseHoveringRect(new Vector2(titleX, origin.Y), new Vector2(right, origin.Y + headerH), true))
            TrackTooltip(np);

        return headerH;
    }

    // ------------------------------------------------------------ Panneau

    private float DrawBody(NowPlaying np, float y)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var outline = Outline;

        // Panneau encadré, dessiné avec la hauteur de l'image précédente avant son contenu. Son fond suit l'opacité
        // réglée, son contour suit l'option « Contour du HUD ».
        if (panelBottom > y)
        {
            var pMin = origin + new Vector2(Edge, y);
            var pMax = origin + new Vector2(width - Edge, panelBottom);
            var opacity = Math.Clamp(Cfg.HudOpacity, 0f, 1f);
            drawList.AddRectFilled(pMin, pMax, Col(new Vector4(1f, 1f, 1f, 0.045f * opacity)), 8f * S);
            if (Cfg.HudBorder)
                drawList.AddRect(pMin, pMax, Col(new Vector4(1f, 1f, 1f, 0.10f)), 8f * S, ImDrawFlags.None, 1f);
        }

        var pad = MathF.Round(9f * S);
        y += pad;

        if (!np.HasTrack)
        {
            // Rien à afficher : une ligne discrète qui dit pourquoi.
            var iconPx = MathF.Round(ImGui.GetFontSize() * 0.85f);
            var iconW = IconInkWidth(FontAwesomeIcon.Music, iconPx);
            DrawIcon(drawList, FontAwesomeIcon.Music, origin + new Vector2(Inner + iconW / 2f, y + CapMiddle()), TextDim, iconPx);
            var messageX = Inner + iconW + 8f * S;
            var message = Fit(Message(np), width - messageX - Inner);
            Text(drawList, origin + new Vector2(messageX - InkLeft(message), y), TextDim, message, outline);
            y += lineH + pad;
            panelBottom = y;
            return y + Edge;
        }

        // Pochette à gauche, de la hauteur de trois lignes.
        var art = MathF.Round((lineH * 3f + 10f * S) * Math.Clamp(Cfg.CoverScale, 60f, 200f) / 100f);
        var artMin = origin + new Vector2(Inner, y);
        var artMax = artMin + new Vector2(art, art);
        var rounding = 6f * S;
        if (cover != null)
            drawList.AddImageRounded(cover.Handle, artMin, artMax, Vector2.Zero, Vector2.One, Col(Vector4.One), rounding, ImDrawFlags.RoundCornersAll);
        else
        {
            drawList.AddRectFilled(artMin, artMax, Col(InputBg with { W = 0.9f }), rounding);
            DrawIcon(drawList, FontAwesomeIcon.Music, (artMin + artMax) / 2f, TextDim, MathF.Round(art * 0.36f));
        }
        drawList.AddRect(artMin, artMax, Col(new Vector4(1f, 1f, 1f, 0.08f)), rounding, ImDrawFlags.None, 1f);

        // Titre, artiste et album, centrés en hauteur sur la pochette.
        var textX = Inner + art + 10f * S;
        var textW = width - textX - Inner;
        var album = Cfg.ShowAlbum ? np.Album : "";
        var lines = 1 + (np.Artist.Length > 0 ? 1 : 0) + (album.Length > 0 ? 1 : 0);
        var gap = 2f * S;
        var blockH = lines * lineH + (lines - 1) * gap;
        var ty = y + MathF.Round(MathF.Max(0f, (art - blockH) / 2f));
        DrawLine(drawList, origin, textX, ty, textW, np.Title.Length > 0 ? np.Title : "Sans titre", TextMain, outline);
        if (np.Artist.Length > 0)
        {
            ty += lineH + gap;
            DrawLine(drawList, origin, textX, ty, textW, np.Artist, Vector4.Lerp(TextDim, TextMain, 0.35f), outline);
        }
        if (album.Length > 0)
        {
            ty += lineH + gap;
            DrawLine(drawList, origin, textX, ty, textW, album, TextDim, outline);
        }
        if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(artMin, origin + new Vector2(width - Inner, y + art), true))
            TrackTooltip(np);
        y += art;

        var position = np.PositionNow(DateTime.UtcNow);
        var hasTime = np.Duration > TimeSpan.Zero;

        if (Cfg.ShowProgress && hasTime)
        {
            y += MathF.Round(10f * S);
            y = DrawProgress(np, position, y, width);
        }

        if (Cfg.ShowControls || (Cfg.ShowProgress && hasTime))
        {
            y += MathF.Round(6f * S);
            y = DrawControls(np, position, y, width, hasTime && Cfg.ShowProgress);
        }

        y += pad;
        panelBottom = y;
        return y + Edge;
    }

    private static void DrawLine(ImDrawListPtr drawList, Vector2 origin, float x, float y, float width, string text, Vector4 color, float outline)
    {
        var shown = Fit(text, width);
        Text(drawList, origin + new Vector2(x - InkLeft(shown), y), color, shown, outline);
    }

    /// <summary>Barre de progression. Au survol, elle s'épaissit ; un clic déplace la lecture si le lecteur l'accepte.</summary>
    private float DrawProgress(NowPlaying np, TimeSpan position, float y, float width)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var barW = width - Inner * 2f;
        var thin = MathF.Max(3f, MathF.Round(4f * S));
        var reach = MathF.Round(6f * S);

        ImGui.SetCursorPos(new Vector2(Inner, y - reach));
        var clicked = ImGui.InvisibleButton("##progression", new Vector2(barW, thin + reach * 2f));
        var hovered = ImGui.IsItemHovered();
        var grow = Animate(ImGui.GetID("##progressionGrow"), hovered && np.CanSeek ? 1f : 0f, 18f);
        var h = thin + MathF.Round(2f * S) * grow;
        var min = origin + new Vector2(Inner, y + (thin - h) / 2f);
        var max = min + new Vector2(barW, h);
        var progress = (float)Math.Clamp(position.TotalSeconds / np.Duration.TotalSeconds, 0d, 1d);
        drawList.AddRectFilled(min, max, Col(new Vector4(1f, 1f, 1f, 0.14f)), h / 2f);
        if (progress > 0f)
            drawList.AddRectFilled(min, new Vector2(MathF.Max(min.X + h, min.X + barW * progress), max.Y), Col(Accent), h / 2f);

        if (hovered)
        {
            var mouse = Math.Clamp((ImGui.GetMousePos().X - min.X) / barW, 0f, 1f);
            var target = TimeSpan.FromSeconds(np.Duration.TotalSeconds * mouse);
            if (np.CanSeek)
            {
                drawList.AddCircleFilled(new Vector2(min.X + barW * mouse, (min.Y + max.Y) / 2f), h * 0.9f, Col(TextMain), 16);
                Tip.Show($"Aller à {Clock(target)}");
                if (clicked) plugin.Watcher.Send(MediaCommand.Seek, target);
            }
            else
                Tip.Show($"{Clock(position)} sur {Clock(np.Duration)}");
        }
        return y + thin;
    }

    /// <summary>Temps écoulé à gauche, précédent / lecture / suivant au centre, durée à droite.</summary>
    private float DrawControls(NowPlaying np, TimeSpan position, float y, float width, bool times)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var lineH = ImGui.GetTextLineHeight();
        var iconPx = MathF.Round(NativeIconPx() * IconScale);
        var button = MathF.Round(lineH * MathF.Max(1f, IconScale) + 8f * S);
        var axis = y + button / 2f;
        var outline = Outline;

        if (times)
        {
            var textY = MathF.Round(axis - CapMiddle());
            var elapsed = Clock(position);
            Text(drawList, origin + new Vector2(Inner - InkLeft(elapsed), textY), TextDim, elapsed, outline);
            var total = Clock(np.Duration);
            Text(drawList, origin + new Vector2(width - Inner - ImGui.CalcTextSize(total).X, textY), TextDim, total, outline);
        }

        if (Cfg.ShowControls)
        {
            var gap = 6f * S;
            var x = MathF.Round((width - button * 3f - gap * 2f) / 2f);
            ImGui.SetCursorPos(new Vector2(x, y));
            using (ImRaii.Disabled(!np.CanPrevious))
                if (IconButton("##precedent", FontAwesomeIcon.StepBackward, button, Accent, brightIdle: Cfg.TextOutline, px: iconPx,
                               tip: np.CanPrevious ? "Titre précédent" : null))
                    plugin.Watcher.Send(MediaCommand.Previous);
            ImGui.SetCursorPos(new Vector2(x + button + gap, y));
            var playing = np.State == PlayState.Playing;
            using (ImRaii.Disabled(!np.CanToggle))
                if (IconButton("##lecture", playing ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, button, Accent,
                               brightIdle: true, px: iconPx, tip: np.CanToggle ? (playing ? "Mettre en pause" : "Reprendre la lecture") : null))
                    plugin.Watcher.Send(MediaCommand.Toggle);
            ImGui.SetCursorPos(new Vector2(x + (button + gap) * 2f, y));
            using (ImRaii.Disabled(!np.CanNext))
                if (IconButton("##suivant", FontAwesomeIcon.StepForward, button, Accent, brightIdle: Cfg.TextOutline, px: iconPx,
                               tip: np.CanNext ? "Titre suivant" : null))
                    plugin.Watcher.Send(MediaCommand.Next);
        }
        return y + button;
    }

    private void TrackTooltip(NowPlaying np)
    {
        using (Tip.Begin())
        {
            Tip.Title(np.Title.Length > 0 ? np.Title : "Sans titre");
            if (np.Artist.Length > 0) Tip.Line(FontAwesomeIcon.User, Accent, np.Artist);
            if (np.Album.Length > 0) Tip.Line(FontAwesomeIcon.CompactDisc, Accent, np.Album);
            if (np.Duration > TimeSpan.Zero)
                Tip.Line(FontAwesomeIcon.Clock, Accent, $"{Clock(np.PositionNow(DateTime.UtcNow))} sur {Clock(np.Duration)}");
            Tip.Note(np.State == PlayState.Playing ? $"En lecture dans {np.Source}" : $"En pause dans {np.Source}");
        }
    }

    private string Message(NowPlaying np) => np.State switch
    {
        PlayState.Unavailable => "Lecture introuvable sur ce système",
        PlayState.Stopped => "Aucun titre en cours",
        _ => Cfg.AppleOnly ? "Apple Music n'est pas ouvert" : "Aucun lecteur ouvert",
    };

    /// <summary>Durée au format 3:07, ou 1:02:07 au-delà d'une heure.</summary>
    internal static string Clock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }
}
