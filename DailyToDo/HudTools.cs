using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using static DailyToDo.Ui;

namespace DailyToDo;

/// <summary>
/// La case « ⋯ » d'un HUD, invisible au repos : au survol, elle apparaît dans le coin en haut à droite, à la hauteur de
/// la première ligne, qui lui laisse la place. Un clic ouvre le menu du HUD (replier, verrouiller, masquer, réglages) ;
/// la glisser déplace le HUD. Elle ne sort jamais du HUD et ne cache rien.
/// </summary>
internal sealed class HudTools
{
    private const string Menu = "##menuHud";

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

    /// <summary>Largeur à laisser libre à droite de la première ligne, pour une case de cette hauteur.</summary>
    internal float Reserve(float cell, float edge) => Visible ? cell + edge : 0f;

    /// <summary>Dessine la case (de côté <paramref name="cell"/>) contre le bord droit, puis son menu.</summary>
    internal void Draw(float y, float cell, float edge, float iconPx, bool collapsed, bool locked,
                       Action toggleCollapse, Action toggleLock, Action hide, Action settings)
    {
        if (Visible)
        {
            var hudPos = ImGui.GetWindowPos();
            var x = ImGui.GetWindowSize().X - edge - cell;
            var min = hudPos + new Vector2(x, y);
            var max = min + new Vector2(cell, cell);
            var drawList = ImGui.GetWindowDrawList();
            // Un fond, pour qu'elle se voie aussi sur un HUD transparent.
            drawList.AddRectFilled(min, max, Col(Tip.Background));
            ImGui.SetCursorPos(new Vector2(x, y));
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
            drawList.AddRect(min, max, Col(Tip.Rule), 0f, ImDrawFlags.None, 1f);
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
