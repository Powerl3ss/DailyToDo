using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static DailyToDo.Ui;

namespace DailyToDo;

/// <summary>
/// La case « ⋯ » d'un HUD, invisible au repos : au survol, elle apparaît collée dans le coin en haut à droite, toujours
/// à la même taille, et les lignes qu'elle touche lui laissent la place. Un clic ouvre le menu du HUD (replier, verrouiller, masquer, réglages) ;
/// la glisser déplace le HUD. Elle ne sort jamais du HUD et ne cache rien.
/// </summary>
internal sealed class HudTools
{
    private const string Menu = "##menuHud";

    /// <summary>Taille de l'icône : 90 % de sa taille native, comme tous les boutons d'en-tête des plugins.</summary>
    private const float IconScale = 0.9f;

    /// <summary>Hauteur, sans le contour, d'un HUD réduit à une ligne (replié ou vide) : la même dans tous les plugins.</summary>
    internal static float Bar => MathF.Round(ImGui.GetTextLineHeight() + Tip.U(20f));

    /// <summary>Côté de la case. Sur un HUD d'une ligne, elle en prend toute la hauteur ; l'icône garde sa taille.</summary>
    private float cell;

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
    internal void Update(float edge)
    {
        cell = ImGui.GetWindowSize().Y <= Bar + edge * 2f + 1.5f ? Bar : MathF.Round(ImGui.GetTextLineHeight() + Tip.U(14f));
        Visible = held || ImGui.IsPopupOpen(Menu) || ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
    }

    /// <summary>Largeur à laisser libre à droite d'une ligne qui commence à cette hauteur : zéro si la case ne la touche pas.</summary>
    internal float Reserve(float y, float edge) => Visible && y < edge + cell - Tip.U(2f) ? cell + 1f + edge : 0f;

    /// <summary>Dessine la case dans le coin, juste à l'intérieur du contour, puis son menu.</summary>
    internal void Draw(float edge, bool collapsed, bool locked,
                       Action toggleCollapse, Action toggleLock, Action hide, Action settings)
    {
        if (Visible)
        {
            var hudPos = ImGui.GetWindowPos();
            var hudSize = ImGui.GetWindowSize();
            var iconPx = MathF.Round(NativeIconPx() * IconScale * ImGui.GetFontSize() / 16f);
            var x = hudSize.X - edge - cell;
            var min = hudPos + new Vector2(x, edge);
            var max = min + new Vector2(cell, cell);
            var drawList = ImGui.GetWindowDrawList();
            // Un fond, pour qu'elle se voie aussi sur un HUD transparent.
            drawList.AddRectFilled(min, max, Col(Tip.Background));
            ImGui.SetCursorPos(new Vector2(x, edge));
            var clicked = IconButton("##outils", FontAwesomeIcon.EllipsisH, cell, Tip.Mist, ImGui.IsPopupOpen(Menu), brightIdle: true, px: iconPx);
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
            var rule = Col(Tip.Rule);
            var below = edge + cell < hudSize.Y - 1.5f;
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
