using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace Pomme;

/// <summary>Palette et petits dessins communs au HUD et aux réglages, dans l'esprit de BetterChat.</summary>
internal static class Ui
{
    internal static readonly Vector4 WindowBg = new(0.071f, 0.078f, 0.106f, 1f);
    internal static readonly Vector4 PanelBg = new(0.110f, 0.118f, 0.153f, 1f);
    internal static readonly Vector4 InputBg = new(0.157f, 0.165f, 0.212f, 1f);
    internal static readonly Vector4 InputBgHover = new(0.205f, 0.213f, 0.265f, 1f);
    internal static readonly Vector4 PopupBg = new(0.09f, 0.10f, 0.13f, 0.98f);
    internal static readonly Vector4 Line = new(1f, 1f, 1f, 0.075f);
    internal static readonly Vector4 Hover = new(1f, 1f, 1f, 0.06f);
    internal static readonly Vector4 TextMain = new(0.93f, 0.94f, 0.97f, 1f);
    internal static readonly Vector4 TextDim = new(0.60f, 0.63f, 0.71f, 1f);
    internal static readonly Vector4 Success = new(0.43f, 0.88f, 0.62f, 1f);
    internal static readonly Vector4 Danger = new(1f, 0.47f, 0.47f, 1f);

    internal static float S => ImGuiHelpers.GlobalScale;
    internal static uint Col(Vector4 color) => ImGui.GetColorU32(color);

    private static readonly Dictionary<uint, float> Animated = new();

    /// <summary>Rapproche en douceur une valeur de sa cible. La première fois, elle part de la cible.</summary>
    internal static float Animate(uint key, float target, float speed = 16f)
    {
        var dt = Math.Clamp(ImGui.GetIO().DeltaTime, 0f, 0.1f);
        if (!Animated.TryGetValue(key, out var value))
            value = target;
        value += (target - value) * (1f - MathF.Exp(-speed * dt));
        if (MathF.Abs(target - value) < 0.0005f)
            value = target;
        Animated[key] = value;
        return value;
    }

    // ------------------------------------------------------------ Mesures du dessin réel
    // Les cases des caractères gardent de la place pour les accents en haut et les jambages en bas : centrer une case
    // ne centre pas le dessin. Tout ce qui accompagne un texte s'aligne donc sur le dessin, mesuré dans la police.

    /// <summary>Milieu du dessin des majuscules depuis le haut de la ligne : le centre visuel du texte.</summary>
    internal static unsafe float CapMiddle()
    {
        var font = ImGui.GetFont();
        var glyph = font.FindGlyph('E');
        if (glyph == null || font.FontSize <= 0f)
            return ImGui.GetTextLineHeight() / 2f;
        return (glyph->Y0 + glyph->Y1) * (ImGui.GetFontSize() / font.FontSize) / 2f;
    }

    /// <summary>Hauteur du dessin des majuscules.</summary>
    internal static unsafe float CapHeight()
    {
        var font = ImGui.GetFont();
        var glyph = font.FindGlyph('E');
        if (glyph == null || font.FontSize <= 0f)
            return ImGui.GetTextLineHeight() * 0.5f;
        return (glyph->Y1 - glyph->Y0) * (ImGui.GetFontSize() / font.FontSize);
    }

    /// <summary>
    /// Hauteur d'un trait barrant depuis le haut de la ligne : le milieu des minuscules. Les minuscules occupent
    /// environ 70 % de la hauteur des majuscules sur la même ligne de base, leur milieu est donc 15 % de la hauteur
    /// des majuscules sous le centre visuel du texte (celui sur lequel les anneaux sont déjà alignés).
    /// </summary>
    internal static float LowerMiddle() => CapMiddle() + CapHeight() * 0.15f;

    /// <summary>
    /// Écart entre le centre visuel d'un texte et le milieu de sa case. Un texte posé dans un cadre par ImGui
    /// a son centre visuel au milieu du cadre plus cet écart : les icônes voisines s'y placent aussi.
    /// </summary>
    internal static float Bias => CapMiddle() - ImGui.GetTextLineHeight() / 2f;

    /// <summary>Marge du premier caractère avant son dessin : la retirer aligne le dessin du texte sur une colonne.</summary>
    internal static unsafe float InkLeft(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        var font = ImGui.GetFont();
        var glyph = font.FindGlyph(text[0]);
        if (glyph == null || font.FontSize <= 0f) return 0f;
        return glyph->X0 * (ImGui.GetFontSize() / font.FontSize);
    }

    /// <summary>
    /// Dessin réel d'une icône écrite à la taille <paramref name="px"/> (0 : taille native de la police des icônes),
    /// depuis la position d'écriture.
    /// </summary>
    internal static unsafe (Vector2 Min, Vector2 Max) IconInk(FontAwesomeIcon icon, float px = 0f)
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var size = px > 0f ? px : ImGui.GetFontSize();
            var font = ImGui.GetFont();
            var glyph = font.FindGlyph((char)icon);
            if (glyph == null || font.FontSize <= 0f)
                return (Vector2.Zero, ImGui.CalcTextSize(icon.ToIconString()) * (size / MathF.Max(ImGui.GetFontSize(), 1f)));
            var scale = size / font.FontSize;
            return (new Vector2(glyph->X0, glyph->Y0) * scale, new Vector2(glyph->X1, glyph->Y1) * scale);
        }
    }

    /// <summary>Taille native de la police des icônes.</summary>
    internal static float NativeIconPx()
    {
        using (ImRaii.PushFont(UiBuilder.IconFont))
            return ImGui.GetFontSize();
    }

    /// <summary>Largeur du dessin réel d'une icône.</summary>
    internal static float IconInkWidth(FontAwesomeIcon icon, float px = 0f)
    {
        var (min, max) = IconInk(icon, px);
        return max.X - min.X;
    }

    /// <summary>Icône dont le dessin réel est centré sur un point, calée sur un pixel entier pour rester nette.</summary>
    internal static void DrawIcon(ImDrawListPtr drawList, FontAwesomeIcon icon, Vector2 center, Vector4 color, float px = 0f)
    {
        var (inkMin, inkMax) = IconInk(icon, px);
        var pos = center - (inkMin + inkMax) / 2f;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var size = px > 0f ? px : ImGui.GetFontSize();
            drawList.AddText(ImGui.GetFont(), size, new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y)), Col(color), icon.ToIconString());
        }
    }

    /// <summary>Une icône centrée sur un point, à une taille proportionnelle au texte courant.</summary>
    internal static void Icon(ImDrawListPtr drawList, FontAwesomeIcon icon, Vector2 center, Vector4 color, float scale = 0.8f) =>
        DrawIcon(drawList, icon, center, color, ImGui.GetFontSize() * scale);

    /// <summary>Icône à la taille native, comme dans BetterChat, dessin centré dans le rectangle.</summary>
    internal static void IconCentered(ImDrawListPtr drawList, FontAwesomeIcon icon, Vector2 min, Vector2 max, Vector4 color) =>
        DrawIcon(drawList, icon, (min + max) / 2f, color);

    /// <summary>
    /// Bouton icône identique à ceux de BetterChat : icône à taille native, fond arrondi au survol, teinté quand il est actif.
    /// <paramref name="backdrop"/> pose un léger fond sombre derrière l'icône pour la détacher du décor.
    /// </summary>
    internal static bool IconButton(string id, FontAwesomeIcon icon, float size, Vector4 accent, bool active = false,
                                    string? tip = null, float backdrop = 0f, bool brightIdle = false, float shift = 0f,
                                    float px = 0f)
    {
        var itemMin = ImGui.GetCursorScreenPos();
        // Le fond et l'icône suivent le décalage demandé (centre visuel du texte voisin) ; la zone cliquable reste en place.
        var min = itemMin + new Vector2(0f, MathF.Round(shift));
        var max = min + new Vector2(size, size);
        var clicked = ImGui.InvisibleButton(id, new Vector2(size, size));
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        if (backdrop > 0.001f)
            drawList.AddRectFilled(min, max, Col(new Vector4(0f, 0f, 0f, backdrop)), 7f * S);
        if (active)
            drawList.AddRectFilled(min, max, Col(accent with { W = 0.20f }), 7f * S);
        else if (hovered)
            drawList.AddRectFilled(min, max, Col(Hover), 7f * S);
        var idle = brightIdle ? Vector4.Lerp(TextDim, TextMain, 0.6f) : TextDim;
        DrawIcon(drawList, icon, (min + max) / 2f, active ? accent with { W = 1f } : hovered ? TextMain : idle, px);
        if (hovered && tip != null)
            Tip.Show(tip);
        return clicked;
    }

    /// <summary>Texte avec un contour sombre : il reste lisible sur le décor quand le fond est transparent.</summary>
    internal static void Text(ImDrawListPtr drawList, Vector2 pos, Vector4 color, string text, float outline)
    {
        pos = new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));
        if (outline > 0.01f)
        {
            var shadow = Col(new Vector4(0f, 0f, 0f, Math.Clamp(outline, 0f, 1f) * color.W));
            var o = MathF.Max(1f, MathF.Round(S));
            drawList.AddText(pos + new Vector2(-o, 0f), shadow, text);
            drawList.AddText(pos + new Vector2(o, 0f), shadow, text);
            drawList.AddText(pos + new Vector2(0f, -o), shadow, text);
            drawList.AddText(pos + new Vector2(0f, o), shadow, text);
            drawList.AddText(pos + new Vector2(-o, -o), shadow, text);
            drawList.AddText(pos + new Vector2(o, o), shadow, text);
            drawList.AddText(pos + new Vector2(-o, o), shadow, text);
            drawList.AddText(pos + new Vector2(o, -o), shadow, text);
        }
        drawList.AddText(pos, Col(color), text);
    }

    /// <summary>Raccourcit un texte trop long avec « … » pour tenir dans la largeur donnée.</summary>
    internal static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        const string dots = "…";
        var lo = 0;
        var hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (ImGui.CalcTextSize(text[..mid] + dots).X <= width) lo = mid; else hi = mid - 1;
        }
        return lo == 0 ? dots : text[..lo].TrimEnd() + dots;
    }

    /// <summary>Interrupteur arrondi, comme dans les réglages de BetterChat.</summary>
    internal static bool Switch(string id, ref bool value, Vector4 accent)
    {
        var h = ImGui.GetFrameHeight();
        var trackH = MathF.Round(h * 0.62f);
        var size = new Vector2(MathF.Round(trackH * 1.8f), h);
        var min = ImGui.GetCursorScreenPos();
        var key = ImGui.GetID(id);
        var clicked = ImGui.InvisibleButton(id, size);
        if (clicked) value = !value;
        var hovered = ImGui.IsItemHovered();
        var t = Animate(key, value ? 1f : 0f, 20f);
        // Centré sur le centre visuel du libellé posé à côté par ImGui, pas sur le milieu de la case.
        var trackMin = new Vector2(min.X, MathF.Round(min.Y + (h - trackH) / 2f + Bias));
        var trackMax = trackMin + new Vector2(size.X, trackH);
        var off = hovered ? new Vector4(0.29f, 0.30f, 0.36f, 1f) : new Vector4(0.23f, 0.24f, 0.29f, 1f);
        var drawList = ImGui.GetWindowDrawList();
        var on = accent with { W = 1f };
        drawList.AddRectFilled(trackMin, trackMax, Col(Vector4.Lerp(off, on, t)), trackH / 2f);
        var radius = trackH / 2f - 2.5f * S;
        var knobX = trackMin.X + trackH / 2f + (size.X - trackH) * t;
        // Comme dans BetterChat : allumé, le rond prend une teinte qui tranche sur la piste (sombre sur une piste claire).
        var knob = Vector4.Lerp(Vector4.One, Ink(on), t);
        drawList.AddCircleFilled(new Vector2(knobX, (trackMin.Y + trackMax.Y) / 2f), radius, Col(knob), 24);
        return clicked;
    }

    /// <summary>Bouton en pilule : plein de la couleur d'accent, ou discret.</summary>
    internal static bool Button(string id, string label, Vector4 accent, bool primary = false, bool danger = false, float? width = null)
    {
        var textSize = ImGui.CalcTextSize(label);
        var size = new Vector2(width ?? textSize.X + 24f * S, ImGui.GetFrameHeight());
        var min = ImGui.GetCursorScreenPos();
        var max = min + size;
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        var drawList = ImGui.GetWindowDrawList();
        Vector4 bg, fg;
        if (primary)
        {
            var a = accent with { W = 1f };
            bg = held ? Vector4.Lerp(a, Vector4.Zero with { W = 1f }, 0.20f) : hovered ? Vector4.Lerp(a, Vector4.One, 0.12f) : a;
            fg = Ink(a);
        }
        else
        {
            bg = held ? accent with { W = 0.25f } : hovered ? InputBgHover : InputBg;
            fg = danger && hovered ? Danger : TextMain;
        }
        drawList.AddRectFilled(min, max, Col(bg), size.Y / 2f);
        drawList.AddText(new Vector2(MathF.Round(min.X + (size.X - textSize.X) / 2f), MathF.Round(min.Y + (size.Y - textSize.Y) / 2f)), Col(fg), label);
        return clicked;
    }

    /// <summary>Texte sombre sur une couleur claire, clair sur une couleur sombre.</summary>
    internal static Vector4 Ink(Vector4 background)
    {
        var luminance = 0.2126f * background.X + 0.7152f * background.Y + 0.0722f * background.Z;
        return luminance > 0.55f ? new Vector4(0.07f, 0.06f, 0.10f, 1f) : Vector4.One;
    }

    /// <summary>Coche dessinée à la main, centrée sur un point.</summary>
    internal static void Check(ImDrawListPtr drawList, Vector2 center, float size, Vector4 color, float thickness)
    {
        drawList.PathLineTo(center + new Vector2(-0.50f, 0.02f) * size);
        drawList.PathLineTo(center + new Vector2(-0.15f, 0.36f) * size);
        drawList.PathLineTo(center + new Vector2(0.52f, -0.34f) * size);
        drawList.PathStroke(Col(color), ImDrawFlags.None, thickness);
    }

    /// <summary>Anneau de progression : la piste complète, puis la part accomplie dans la couleur d'accent.</summary>
    internal static void Ring(ImDrawListPtr drawList, Vector2 center, float radius, float progress, Vector4 track, Vector4 fill, float thickness)
    {
        const int segments = 40;
        drawList.PathArcTo(center, radius, 0f, MathF.Tau, segments);
        drawList.PathStroke(Col(track), ImDrawFlags.Closed, thickness);
        if (progress <= 0f) return;
        var start = -MathF.PI / 2f;
        drawList.PathArcTo(center, radius, start, start + MathF.Tau * Math.Clamp(progress, 0f, 1f), segments);
        drawList.PathStroke(Col(fill), ImDrawFlags.None, thickness);
    }
}
