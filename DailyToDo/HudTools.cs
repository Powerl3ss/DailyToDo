using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using static DailyToDo.Ui;

namespace DailyToDo;

/// <summary>
/// Les boutons d'un HUD, invisibles au repos : au survol, une rangée de cases apparaît juste au-dessus de lui, contre
/// son bord droit (dessous s'il touche le haut de l'écran). Elle est à part du HUD : elle ne cache aucune ligne. La
/// première case sert de poignée pour déplacer le HUD.
/// </summary>
internal sealed class HudTools
{
    // Les cases restent un court instant après la sortie de la souris, pour qu'on ait le temps de les rejoindre.
    private const double Linger = 0.3;

    private const ImGuiWindowFlags WindowFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;

    private double lastOver = double.MinValue;
    private Vector2? moveTo;

    /// <summary>À appeler avant l'ouverture de la fenêtre du HUD : applique le déplacement demandé par la poignée.</summary>
    internal void ApplyMove()
    {
        if (moveTo is { } to)
            ImGui.SetNextWindowPos(to, ImGuiCond.Always);
        moveTo = null;
    }

    /// <summary>À appeler pendant le dessin du HUD, avec sa police. Les cases sont données de gauche à droite.</summary>
    internal void Draw(string id, bool movable, float iconPx, params (FontAwesomeIcon Icon, bool Active, Action Click)[] buttons)
    {
        var hudPos = ImGui.GetWindowPos();
        var hudSize = ImGui.GetWindowSize();
        var time = ImGui.GetTime();
        if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
            lastOver = time;
        var reveal = Animate(ImGui.GetID("##boutonsHud"), time - lastOver < Linger ? 1f : 0f, 18f);
        if (reveal < 0.02f) return;

        var cell = MathF.Round(ImGui.GetTextLineHeight() + Tip.U(14f));
        var count = buttons.Length + (movable ? 1 : 0);
        var size = new Vector2(count * (cell + 1f) + 1f, cell + 2f);
        // Un pixel de recouvrement : les deux contours n'en font qu'un, et la souris passe de l'un à l'autre sans trou.
        var pos = new Vector2(hudPos.X + hudSize.X - size.X, hudPos.Y - size.Y + 1f);
        if (pos.Y < ImGuiHelpers.MainViewport.WorkPos.Y)
            pos.Y = hudPos.Y + hudSize.Y - 1f;

        using var style = ImRaii.PushStyle(ImGuiStyleVar.Alpha, reveal * ImGui.GetStyle().Alpha)
                                .Push(ImGuiStyleVar.WindowPadding, Vector2.Zero)
                                .Push(ImGuiStyleVar.WindowRounding, 0f)
                                .Push(ImGuiStyleVar.WindowBorderSize, 1f)
                                .Push(ImGuiStyleVar.WindowMinSize, Vector2.One);
        using var colors = ImRaii.PushColor(ImGuiCol.WindowBg, Tip.Background).Push(ImGuiCol.Border, Tip.Rule);
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        if (ImGui.Begin(id, WindowFlags))
        {
            var drawList = ImGui.GetWindowDrawList();
            var origin = ImGui.GetWindowPos();
            var rule = Col(Tip.Rule);
            var x = 1f;

            void Next()
            {
                x += cell + 1f;
                if (x < size.X - 1f)
                    drawList.AddRectFilled(origin + new Vector2(x - 1f, 1f), origin + new Vector2(x, 1f + cell), rule);
            }

            if (movable)
            {
                ImGui.SetCursorPos(new Vector2(x, 1f));
                IconButton("##deplacer", FontAwesomeIcon.ArrowsAlt, cell, Tip.Mist, px: iconPx);
                if (ImGui.IsItemHovered() || ImGui.IsItemActive())
                    ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
                if (ImGui.IsItemActive())
                {
                    lastOver = time;
                    var delta = ImGui.GetIO().MouseDelta;
                    if (delta != Vector2.Zero)
                        moveTo = hudPos + delta;
                }
                Next();
            }

            for (var i = 0; i < buttons.Length; i++)
            {
                ImGui.SetCursorPos(new Vector2(x, 1f));
                ImGui.PushID(i);
                if (IconButton("##case", buttons[i].Icon, cell, Tip.Mist, buttons[i].Active, px: iconPx))
                    buttons[i].Click();
                ImGui.PopID();
                Next();
            }

            if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
                lastOver = time;
        }
        ImGui.End();
    }
}
