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
    private static Vector4 Accent => Tip.Mist;

    private IDisposable? windowStyle;
    private IDisposable? windowColors;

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
                            .Push(ImGuiStyleVar.WindowRounding, 0f)
                            .Push(ImGuiStyleVar.WindowBorderSize, Cfg.HudBorder ? 1f : 0f)
                            .Push(ImGuiStyleVar.WindowMinSize, new Vector2(40f, 20f) * S)
                            .Push(ImGuiStyleVar.PopupRounding, 0f);
        windowColors = ImRaii.PushColor(ImGuiCol.WindowBg, WindowBg with { W = opacity })
                             .Push(ImGuiCol.Border, Tip.Rule)
                             .Push(ImGuiCol.PopupBg, PopupBg)
                             .Push(ImGuiCol.ResizeGrip, Tip.Mist with { W = 0.06f })
                             .Push(ImGuiCol.ResizeGripHovered, Tip.Mist with { W = 0.4f })
                             .Push(ImGuiCol.ResizeGripActive, Tip.Mist with { W = 0.7f });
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

    /// <summary>Taille des icônes de l'en-tête et des commandes de lecture : 90 % de leur taille native, la même dans tous les plugins.</summary>
    private const float IconScale = 0.9f;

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
            var y = DrawHeader(np);
            if (!Cfg.HudCollapsed)
                y = DrawBody(np, y);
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

    /// <summary>
    /// En-tête : une rangée de cases carrées collées au bord droit, séparées par des filets verticaux, et un filet sous
    /// toute la largeur. De droite à gauche : réglages, masquer, verrou (inversé quand il est mis), repli. Replié, le
    /// titre écouté s'affiche à gauche ; l'espace libre sert à déplacer le HUD.
    /// </summary>
    private float DrawHeader(NowPlaying np)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var cell = MathF.Round(lineH + U(14f));
        var iconPx = MathF.Round(NativeIconPx() * IconScale * ImGui.GetFontSize() / 16f);
        var rule = Col(Tip.Rule);

        // Le contour du HUD occupe la première ligne et la dernière colonne de pixels : les cases commencent juste
        // à l'intérieur, pour que chaque icône soit au centre exact de la case qu'on voit.
        var b = Cfg.HudBorder ? 1f : 0f;
        var x = width - b - cell;
        void Cell(string id, FontAwesomeIcon icon, bool active, Action action)
        {
            ImGui.SetCursorPos(new Vector2(x, b));
            if (IconButton(id, icon, cell, Accent, active, brightIdle: Cfg.TextOutline, px: iconPx))
                action();
            drawList.AddRectFilled(origin + new Vector2(x - 1f, b), origin + new Vector2(x, b + cell), rule);
            x -= cell + 1f;
        }

        Cell("##reglages", FontAwesomeIcon.Cog, false, plugin.ToggleSettings);
        Cell("##masquer", FontAwesomeIcon.EyeSlash, false, plugin.ToggleHud);
        Cell("##verrou", FontAwesomeIcon.Thumbtack, Cfg.HudLocked, () => { Cfg.HudLocked = !Cfg.HudLocked; plugin.Save(); });
        Cell("##repli", Cfg.HudCollapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp, false,
             () => { Cfg.HudCollapsed = !Cfg.HudCollapsed; plugin.Save(); });

        if (Cfg.HudCollapsed && np.HasTrack)
        {
            var right = origin.X + x + cell - U(10f);
            var titleX = origin.X + Inner;
            var textY = origin.Y + b + MathF.Floor((cell - lineH) / 2f);
            drawList.PushClipRect(origin, new Vector2(right, origin.Y + b + cell), true);
            var title = Fit(Plugin.Line(np), MathF.Max(U(20f), right - titleX));
            Text(drawList, new Vector2(titleX - InkLeft(title), textY), TextMain, title, Outline);
            drawList.PopClipRect();
        }

        if (!Cfg.HudCollapsed)
            drawList.AddRectFilled(origin + new Vector2(0f, b + cell), origin + new Vector2(width, b + cell + 1f), rule);
        return b + cell + 1f;
    }

    // ------------------------------------------------------------ Panneau

    private float DrawBody(NowPlaying np, float y)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var outline = Outline;

        var pad = U(10f);
        y += pad;

        if (!np.HasTrack)
        {
            // Rien à afficher : une ligne discrète qui dit pourquoi.
            var iconPx = MathF.Round(ImGui.GetFontSize() * 0.85f);
            var iconW = IconInkWidth(FontAwesomeIcon.Music, iconPx);
            DrawIcon(drawList, FontAwesomeIcon.Music, origin + new Vector2(Inner + iconW / 2f, y + CapMiddle()), TextDim, iconPx);
            var messageX = Inner + iconW + U(8f);
            var message = Fit(Message(np), width - messageX - Inner);
            Text(drawList, origin + new Vector2(messageX - InkLeft(message), y), TextDim, message, outline);
            y += lineH + pad;
            return y;
        }

        // Pochette à gauche, de la hauteur de trois lignes.
        var art = MathF.Round((lineH * 3f + U(10f)) * Math.Clamp(Cfg.CoverScale, 60f, 200f) / 100f);
        var artMin = origin + new Vector2(Inner, y);
        var artMax = artMin + new Vector2(art, art);
        // Pochette à angles vifs, cerclée d'un filet.
        if (cover != null)
            drawList.AddImage(cover.Handle, artMin, artMax);
        else
        {
            drawList.AddRectFilled(artMin, artMax, Col(InputBg));
            DrawIcon(drawList, FontAwesomeIcon.Music, (artMin + artMax) / 2f, TextDim, MathF.Round(art * 0.36f));
        }
        drawList.AddRect(artMin, artMax, Col(Tip.Rule), 0f, ImDrawFlags.None, 1f);

        // Titre, artiste et album, centrés en hauteur sur la pochette.
        var textX = Inner + art + U(10f);
        var textW = width - textX - Inner;
        var album = Cfg.ShowAlbum ? np.Album : "";
        var lines = 1 + (np.Artist.Length > 0 ? 1 : 0) + (album.Length > 0 ? 1 : 0);
        var gap = U(2f);
        var blockH = lines * lineH + (lines - 1) * gap;
        var ty = y + MathF.Round(MathF.Max(0f, (art - blockH) / 2f));
        DrawLine(drawList, origin, textX, ty, textW, np.Title.Length > 0 ? np.Title : "Sans titre", TextMain, outline);
        if (np.Artist.Length > 0)
        {
            ty += lineH + gap;
            DrawLine(drawList, origin, textX, ty, textW, np.Artist, Vector4.Lerp(TextDim, TextMain, 0.35f), outline, true);
        }
        if (album.Length > 0)
        {
            ty += lineH + gap;
            DrawLine(drawList, origin, textX, ty, textW, album, TextDim, outline, true);
        }
        y += art;

        var position = np.PositionNow(DateTime.UtcNow);
        var hasTime = np.Duration > TimeSpan.Zero;

        if (Cfg.ShowProgress && hasTime)
        {
            y += U(10f);
            y = DrawProgress(np, position, y, width);
        }

        if (Cfg.ShowControls || (Cfg.ShowProgress && hasTime))
        {
            y += U(6f);
            y = DrawControls(np, position, y, width, hasTime && Cfg.ShowProgress);
        }

        y += pad;
        return y;
    }

    private static void DrawLine(ImDrawListPtr drawList, Vector2 origin, float x, float y, float width, string text, Vector4 color, float outline, bool light = false)
    {
        using var font = light ? Tip.Fonts.Push(false, ImGui.GetFontSize()) : null;
        var shown = Fit(text, width);
        Text(drawList, origin + new Vector2(x - InkLeft(shown), y), color, shown, outline);
    }

    /// <summary>Barre de progression. Au survol, elle s'épaissit ; un clic déplace la lecture si le lecteur l'accepte.</summary>
    private float DrawProgress(NowPlaying np, TimeSpan position, float y, float width)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var barW = width - Inner * 2f;
        var thin = MathF.Max(3f, U(3f));
        var reach = U(6f);

        ImGui.SetCursorPos(new Vector2(Inner, y - reach));
        var clicked = ImGui.InvisibleButton("##progression", new Vector2(barW, thin + reach * 2f));
        var hovered = ImGui.IsItemHovered();
        var grow = Animate(ImGui.GetID("##progressionGrow"), hovered && np.CanSeek ? 1f : 0f, 18f);
        var h = thin + U(2f) * grow;
        var min = origin + new Vector2(Inner, y + (thin - h) / 2f);
        var max = min + new Vector2(barW, h);
        var progress = (float)Math.Clamp(position.TotalSeconds / np.Duration.TotalSeconds, 0d, 1d);
        // Barre à angles droits : la piste en filet clair, la part écoulée pleine.
        drawList.AddRectFilled(min, max, Col(Tip.Mist with { W = 0.16f }));
        if (progress > 0f)
            drawList.AddRectFilled(min, new Vector2(MathF.Max(min.X + 1f, MathF.Round(min.X + barW * progress)), max.Y), Col(Tip.Mist));

        if (hovered)
        {
            var mouse = Math.Clamp((ImGui.GetMousePos().X - min.X) / barW, 0f, 1f);
            var target = TimeSpan.FromSeconds(np.Duration.TotalSeconds * mouse);
            if (np.CanSeek)
            {
                // Repère de la position visée : un trait vertical.
                var mx = MathF.Round(min.X + barW * mouse);
                drawList.AddRectFilled(new Vector2(mx - 1f, min.Y - U(3f)), new Vector2(mx + 1f, max.Y + U(3f)), Col(TextMain));
                if (clicked) plugin.Watcher.Send(MediaCommand.Seek, target);
            }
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
        var button = MathF.Round(lineH + U(10f));
        var iconScaled = MathF.Round(iconPx * ImGui.GetFontSize() / 16f);
        var axis = y + button / 2f;
        var outline = Outline;

        if (times)
        {
            using var font = Tip.Fonts.Push(false, ImGui.GetFontSize());
            var textY = MathF.Round(axis - CapMiddle());
            var elapsed = Clock(position);
            Text(drawList, origin + new Vector2(Inner - InkLeft(elapsed), textY), TextDim, elapsed, outline);
            var total = Clock(np.Duration);
            Text(drawList, origin + new Vector2(width - Inner - ImGui.CalcTextSize(total).X, textY), TextDim, total, outline);
        }

        if (Cfg.ShowControls)
        {
            var gap = U(4f);
            var x = MathF.Round((width - button * 3f - gap * 2f) / 2f);
            ImGui.SetCursorPos(new Vector2(x, y));
            using (ImRaii.Disabled(!np.CanPrevious))
                if (IconButton("##precedent", FontAwesomeIcon.StepBackward, button, Accent, brightIdle: Cfg.TextOutline, px: iconScaled))
                    plugin.Watcher.Send(MediaCommand.Previous);
            ImGui.SetCursorPos(new Vector2(x + button + gap, y));
            var playing = np.State == PlayState.Playing;
            using (ImRaii.Disabled(!np.CanToggle))
                // Lecture : la commande principale, inversée.
                if (IconButton("##lecture", playing ? FontAwesomeIcon.Pause : FontAwesomeIcon.Play, button, Accent, true,
                               brightIdle: true, px: iconScaled))
                    plugin.Watcher.Send(MediaCommand.Toggle);
            ImGui.SetCursorPos(new Vector2(x + (button + gap) * 2f, y));
            using (ImRaii.Disabled(!np.CanNext))
                if (IconButton("##suivant", FontAwesomeIcon.StepForward, button, Accent, brightIdle: Cfg.TextOutline, px: iconScaled))
                    plugin.Watcher.Send(MediaCommand.Next);
        }
        return y + button;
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
