using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static Pomme.Ui;

namespace Pomme;

/// <summary>
/// La case « ⋯ » d'un HUD, invisible au repos : au survol, elle apparaît collée dans le coin en haut à droite, toujours
/// à la même taille, et les lignes qu'elle touche lui laissent la place. Un clic ouvre le menu du HUD (replier, verrouiller, masquer, réglages) ;
/// la glisser déplace le HUD. Elle ne sort jamais du HUD et ne cache rien.
/// </summary>
internal sealed class HudTools
{
    private const string Menu = "##menuHud";

    /// <summary>Côté de la case, en pixels : le même partout, HUD ouvert ou replié, quelle que soit la taille du texte.</summary>
    private const float Cell = 34f;

    /// <summary>Largeur des trois points, la moitié de la case. Dessinés à la main pour être centrés exactement.</summary>
    private const float DotsWidth = Cell / 2f;
    private const float DotSize = 4f;

    /// <summary>Hauteur, sans le contour, d'un HUD d'une ligne : celle de la case, sauf si un très grand texte demande plus.</summary>
    internal static float Bar => MathF.Max(Cell, MathF.Round(ImGui.GetTextLineHeight() + Tip.U(8f)));

    private Vector2? moveTo;
    private Vector2 grab;
    private bool dragged;
    private bool held;

    /// <summary>La case est affichée à cette image.</summary>
    internal bool Visible { get; private set; }

    /// <summary>À appeler avant l'ouverture de la fenêtre du HUD : applique le déplacement demandé.</summary>
    internal void ApplyMove()
    {
        if (moveTo is { } to)
            ImGui.SetNextWindowPos(to, ImGuiCond.Always);
        moveTo = null;
    }

    /// <summary>À appeler au début du dessin du HUD : la mise en page dépend de la présence de la case.</summary>
    internal void Update() =>
        Visible = held || ImGui.IsPopupOpen(Menu) || ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);

    /// <summary>Largeur à laisser libre à droite d'une ligne qui commence à cette hauteur : zéro si la case ne la touche pas.</summary>
    internal float Reserve(float y, float edge) => Visible && y < edge + Cell - Tip.U(2f) ? Cell + 1f + edge : 0f;

    /// <summary>Dessine la case dans le coin, juste à l'intérieur du contour, puis son menu.</summary>
    internal void Draw(float edge, bool collapsed, bool locked,
                       Action toggleCollapse, Action toggleLock, Action hide, Action settings)
    {
        if (Visible)
        {
            var hudPos = ImGui.GetWindowPos();
            var hudSize = ImGui.GetWindowSize();
            var x = hudSize.X - edge - Cell;
            var min = hudPos + new Vector2(x, edge);
            var max = min + new Vector2(Cell, Cell);
            var drawList = ImGui.GetWindowDrawList();
            // Un fond, pour qu'elle se voie aussi sur un HUD transparent.
            Tip.Cell(drawList, min, max, Tip.Background);
            if (Tip.Soft) Tip.Cell(drawList, min, max, Hover);
            ImGui.SetCursorPos(new Vector2(x, edge));
            var clicked = ImGui.InvisibleButton("##outils", new Vector2(Cell, Cell));
            var open = ImGui.IsPopupOpen(Menu);
            var hovered = ImGui.IsItemHovered();
            if (open)
                Tip.Cell(drawList, min, max, Tip.Mist);
            else if (hovered)
                Tip.Cell(drawList, min, max, Hover);
            var ink = Col(open ? Tip.Carbon : hovered ? TextMain : Vector4.Lerp(TextDim, TextMain, 0.6f));
            var center = (min + max) / 2f;
            for (var i = -1; i <= 1; i++)
                drawList.AddCircleFilled(center + new Vector2(i * (DotsWidth - DotSize) / 2f, 0f), DotSize / 2f, ink, 16);
            var mouse = ImGui.GetIO().MousePos;
            if (ImGui.IsItemActivated())
            {
                grab = mouse - hudPos;
                dragged = false;
            }
            held = ImGui.IsItemActive();
            if (held && !locked && (dragged || ImGui.IsMouseDragging(ImGuiMouseButton.Left)))
            {
                dragged = true;
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                moveTo = mouse - grab;
            }
            // Un filet à gauche et un dessous : en haut et à droite, le contour du HUD suffit.
            var rule = Col(Tip.CellRule);
            var below = edge + Cell < hudSize.Y - 1.5f;
            drawList.AddRectFilled(new Vector2(min.X - 1f, min.Y), new Vector2(min.X, max.Y + (below ? 1f : 0f)), rule);
            if (below)
                drawList.AddRectFilled(new Vector2(min.X, max.Y), new Vector2(max.X, max.Y + 1f), rule);
            if (clicked && !dragged)
                ImGui.OpenPopup(Menu);
        }
        else
        {
            held = false;
        }

        if (!Tip.BeginMenu(Menu)) return;
        if (Tip.MenuItem(collapsed ? "Déplier" : "Replier", collapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp)) toggleCollapse();
        if (Tip.MenuItem("Verrouiller la position", FontAwesomeIcon.Thumbtack, toggled: locked)) toggleLock();
        if (Tip.MenuItem("Masquer le HUD", FontAwesomeIcon.EyeSlash)) hide();
        if (Tip.MenuItem("Réglages", FontAwesomeIcon.Cog)) settings();
        Tip.EndMenu();
    }
}
