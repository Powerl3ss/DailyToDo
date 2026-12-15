using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static DailyToDo.Ui;

namespace DailyToDo;

/// <summary>
/// Le carnet posé sur l'écran : un en-tête qui sert de poignée, puis les objectifs par rythme.
/// La hauteur suit le contenu, la largeur se règle avec la poignée en bas à droite.
/// </summary>
internal sealed class HudWindow : Window, IDisposable
{
    private const ImGuiWindowFlags BaseFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse |
        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse |
        ImGuiWindowFlags.NoFocusOnAppearing;

    internal static readonly string[] Labels = { "Chaque jour", "Grande compagnie", "Chaque semaine", "Sans reset" };

    private const float MinWidth = 230f;
    private const float MaxWidth = 720f;

    private readonly Plugin plugin;
    private Configuration Cfg => plugin.Config;
    private Vector4 Accent => Cfg.AccentColor with { W = 1f };

    private IFontHandle? font;
    private float fontPx;
    private IDisposable? windowStyle;
    private IDisposable? windowColors;

    private float measured; // hauteur du contenu à l'image précédente, sans l'échelle de l'interface
    private bool resetPosition;
    private string? menuTarget;
    private bool openMenu;
    private readonly Dictionary<string, int> lastCounts = new();
    private readonly Dictionary<string, double> flashes = new();

    public HudWindow(Plugin plugin) : base("DailyToDo###Powerl3ssDailyToDoHud", BaseFlags)
    {
        this.plugin = plugin;
        RespectCloseHotkey = false; // Échap ne doit pas faire disparaître le HUD
        IsOpen = true;
        Size = new Vector2(300, 260);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose() => font?.Dispose();

    internal void ResetPosition() => resetPosition = true;

    internal void Clear()
    {
        lastCounts.Clear();
        flashes.Clear();
        menuTarget = null;
        openMenu = false;
    }

    public override bool DrawConditions()
    {
        return Cfg.HudVisible && plugin.Current != null && !Plugin.HiddenByGame &&
               !(Cfg.HideInCombat && Plugin.InCombat) && !(Cfg.HideInDuty && Plugin.InDuty);
    }

    public override void PreDraw()
    {
        // Au premier affichage, à droite de l'écran, sous la minimap.
        var viewport = ImGuiHelpers.MainViewport;
        var home = viewport.Pos + new Vector2(viewport.Size.X - 340f * S, viewport.Size.Y * 0.30f);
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
                             // Fin contour clair, comme le chat de BetterChat. Il reste visible même sans fond.
                             .Push(ImGuiCol.Border, new Vector4(1f, 1f, 1f, 0.12f))
                             .Push(ImGuiCol.PopupBg, PopupBg)
                             .Push(ImGuiCol.Header, Accent with { W = 0.18f })
                             .Push(ImGuiCol.HeaderHovered, Accent with { W = 0.28f })
                             .Push(ImGuiCol.HeaderActive, Accent with { W = 0.38f })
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

    /// <summary>Le contour s'efface à mesure que le fond devient opaque, où il ne sert plus à rien.</summary>
    private float Outline => Cfg.TextOutline ? Math.Clamp(1.1f - Cfg.HudOpacity, 0.2f, 1f) : 0f;

    public override void Draw()
    {
        var agenda = plugin.Current;
        if (agenda == null) return;
        var now = DateTimeOffset.UtcNow;
        if (agenda.Refresh(now)) plugin.Save();

        // La fenêtre n'a pas de marges, mais ses infobulles et ses menus en ont besoin.
        using var popupPadding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(10f, 8f) * S);

        var handle = Font();
        using (handle != null ? handle.Push() : null)
        {
            var y = DrawHeader(agenda);
            if (!Cfg.HudCollapsed)
                y = DrawBody(agenda, now, y);
            measured = MathF.Ceiling(y / S);
            DrawMenu(agenda);
        }

        // Dessins placés avec SetCursorPos : un élément final valide la mise en page pour ImGui.
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.Dummy(Vector2.One);
    }

    private static float Pad => 12f * S;

    private float DrawHeader(Agenda agenda)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var headerH = MathF.Round(lineH + 16f * S);
        var visible = agenda.Items.Where(x => !x.Hidden).ToList();
        var done = visible.Count(x => x.Done);
        var total = visible.Count;

        // Boutons à droite, de droite à gauche : masquer, réglages, verrou, repli.
        var button = MathF.Round(lineH + 6f * S);
        var buttonY = MathF.Round((headerH - button) / 2f);
        var x = width - Pad + 4f * S - button;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##masquer", FontAwesomeIcon.EyeSlash, button, Accent, tip: "Masquer le HUD\n/dailytodo pour le réafficher"))
            plugin.ToggleHud();
        x -= button + 2f * S;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##reglages", FontAwesomeIcon.Cog, button, Accent, tip: "Réglages"))
            plugin.ToggleSettings();
        x -= button + 2f * S;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##verrou", FontAwesomeIcon.Thumbtack, button, Accent, Cfg.HudLocked,
                       Cfg.HudLocked ? "Déverrouiller la position" : "Verrouiller la position"))
        {
            Cfg.HudLocked = !Cfg.HudLocked;
            plugin.Save();
        }
        x -= button + 2f * S;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##repli", Cfg.HudCollapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp, button, Accent,
                       tip: Cfg.HudCollapsed ? "Déplier" : "Replier"))
        {
            Cfg.HudCollapsed = !Cfg.HudCollapsed;
            plugin.Save();
        }

        // Titre et compteur, coupés avant les boutons. L'espace libre de l'en-tête sert à déplacer le HUD.
        var textY = origin.Y + MathF.Floor((headerH - lineH) / 2f);
        var iconCenter = new Vector2(origin.X + Pad + lineH * 0.45f, textY + lineH / 2f);
        drawList.PushClipRect(origin, origin + new Vector2(x - 4f * S, headerH), true);
        Icon(drawList, FontAwesomeIcon.ClipboardCheck, iconCenter, Accent, 0.85f);
        var titleX = origin.X + Pad + lineH * 0.9f + 8f * S;
        Text(drawList, new Vector2(titleX, textY), TextMain, "Objectifs", Outline);
        var countX = titleX + ImGui.CalcTextSize("Objectifs").X + 8f * S;
        var complete = total > 0 && done == total;
        Text(drawList, new Vector2(countX, textY), complete ? Success : TextDim, $"{done}/{total}", Outline);
        drawList.PopClipRect();

        // Barre de progression fine sous l'en-tête.
        var ratio = Animate(ImGui.GetID("##progression"), total == 0 ? 0f : (float)done / total, 10f);
        var barH = MathF.Max(2f, MathF.Round(3f * S));
        var barMin = origin + new Vector2(Pad, headerH - barH);
        var barMax = origin + new Vector2(width - Pad, headerH);
        drawList.AddRectFilled(barMin, barMax, Col(new Vector4(1f, 1f, 1f, 0.10f)), barH / 2f);
        if (ratio > 0.001f)
            drawList.AddRectFilled(barMin, new Vector2(barMin.X + (barMax.X - barMin.X) * ratio, barMax.Y),
                                   Col(complete ? Success : Accent), barH / 2f);

        return headerH + (Cfg.HudCollapsed ? 6f * S : 4f * S);
    }

    private float DrawBody(Agenda agenda, DateTimeOffset now, float y)
    {
        var drawList = ImGui.GetWindowDrawList();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var rowH = MathF.Round(lineH + 9f * S);
        var limit = ImGuiHelpers.MainViewport.Size.Y * 0.8f - rowH * 2f;
        var outline = Outline;
        var hiddenRows = 0;
        var any = false;
        var time = ImGui.GetTime();

        // Sans catégories, un léger espace sépare la liste de la barre de progression.
        if (!Cfg.ShowCategories) y += 4f * S;

        foreach (var cycle in Enum.GetValues<Cycle>())
        {
            var rows = agenda.Items.Where(x => x.Cycle == cycle && !x.Hidden && !(agenda.HideDone && x.Done)).ToArray();
            if (rows.Length == 0) continue;
            any = true;

            if (y > limit)
            {
                hiddenRows += rows.Length;
                continue;
            }

            // Titre du rythme et temps restant avant le renouvellement, sauf si les catégories sont masquées.
            if (Cfg.ShowCategories)
            {
                y += 6f * S;
                ImGui.SetCursorPos(new Vector2(0f, y));
                var labelPos = ImGui.GetCursorScreenPos() + new Vector2(Pad, 0f);
                Text(drawList, labelPos, Accent with { W = 0.85f }, Labels[(int)cycle].ToUpperInvariant(), outline);
                if (cycle != Cycle.Once && Cfg.ShowCountdowns)
                {
                    var next = Clock.Next(cycle, now);
                    var left = Remaining(next - now);
                    var leftW = ImGui.CalcTextSize(left).X;
                    var leftPos = new Vector2(labelPos.X + width - Pad * 2f - leftW, labelPos.Y);
                    Text(drawList, leftPos, TextDim, left, outline);
                    if (ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(leftPos, leftPos + new Vector2(leftW, lineH), true))
                        ImGui.SetTooltip($"Renouvellement à {next.ToLocalTime():dd/MM HH:mm} (heure locale)");
                }
                y += lineH + 3f * S;
            }

            foreach (var entry in rows)
            {
                if (y > limit)
                {
                    hiddenRows++;
                    continue;
                }
                ImGui.PushID(entry.Id);
                DrawRow(entry, agenda.IsAutomatic(entry), y, width, rowH, time, outline);
                ImGui.PopID();
                y += rowH;
            }
        }

        if (hiddenRows > 0)
        {
            ImGui.SetCursorPos(new Vector2(0f, y + 2f * S));
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Pad, 0f), TextDim,
                 hiddenRows == 1 ? "et 1 autre objectif" : $"et {hiddenRows} autres objectifs", outline);
            y += lineH + 4f * S;
        }

        var visible = agenda.Items.Where(x => !x.Hidden).ToList();
        if (visible.Count == 0 || !any)
        {
            y += 6f * S;
            ImGui.SetCursorPos(new Vector2(0f, y));
            var pos = ImGui.GetCursorScreenPos() + new Vector2(Pad, 0f);
            Text(drawList, pos, visible.Count > 0 ? Success : TextDim,
                 visible.Count > 0 ? "Tout est fait. Bonne aventure !" : "Aucun objectif affiché.", outline);
            y += lineH + 6f * S;
            ImGui.SetCursorPos(new Vector2(Pad, y));
            if (visible.Count == 0 && Button("##gerer", "Gérer les objectifs", Accent))
                plugin.OpenSettings(true);
            if (visible.Count == 0) y += ImGui.GetFrameHeight();
        }
        else if (visible.All(x => x.Done))
        {
            y += 4f * S;
            ImGui.SetCursorPos(new Vector2(0f, y));
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Pad, 0f), Success, "Tout est fait. Bonne aventure !", outline);
            y += lineH;
        }

        return y + 10f * S;
    }

    private void DrawRow(Entry entry, bool automatic, float y, float width, float rowH, double time, float outline)
    {
        var drawList = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var retainers = automatic && entry.Id == Agenda.RetainersId ? RetainerSummary(plugin.Current!, DateTimeOffset.UtcNow) : null;
        var counter = entry.Goal > 1 || retainers != null;
        var small = MathF.Round(lineH + 2f * S);
        var countText = retainers?.Label ?? (counter ? $"{entry.Count}/{entry.Goal}" : "");
        var countW = counter ? ImGui.CalcTextSize(countText).X : 0f;
        var gap = 4f * S;

        // Positions dans la fenêtre : le compteur s'aligne sur la marge droite, − et + juste avant lui.
        var rowLeft = 4f * S;
        var countLocal = width - Pad - countW;
        var stepsLocal = countLocal - gap * 2f - small * 2f - gap;
        var badgeLocal = (counter ? countLocal - gap * 2f : width - Pad) - small; // icône des objectifs automatiques
        var rowRight = automatic ? width - rowLeft : counter ? stepsLocal - gap : width - rowLeft;

        // Zone cliquable de la ligne, sans les boutons − et + (ils ne doivent pas se chevaucher).
        ImGui.SetCursorPos(new Vector2(rowLeft, y));
        var min = ImGui.GetCursorScreenPos();
        var origin = min - new Vector2(rowLeft, 0f);
        var clicked = ImGui.InvisibleButton("##ligne", new Vector2(MathF.Max(10f, rowRight - rowLeft), rowH));
        var rowHovered = ImGui.IsItemHovered();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            // Ouvert hors de la ligne : sous son identifiant, le menu ne serait pas retrouvé par BeginPopup.
            menuTarget = entry.Id;
            openMenu = true;
        }

        var fullMax = origin + new Vector2(width - rowLeft, rowH);
        var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(min, fullMax, true);

        // Un objectif qui avance (à la main ou détecté en jeu) s'illumine un instant.
        if (lastCounts.TryGetValue(entry.Id, out var last) && entry.Count > last)
            flashes[entry.Id] = time;
        lastCounts[entry.Id] = entry.Count;
        if (flashes.TryGetValue(entry.Id, out var at))
        {
            var age = (float)(time - at);
            if (age < 1.2f)
                drawList.AddRectFilled(min, fullMax, Col(Accent with { W = 0.22f * (1f - age / 1.2f) }), 7f * S);
            else
                flashes.Remove(entry.Id);
        }
        if (hovered && !automatic)
            drawList.AddRectFilled(min, fullMax, Col(Hover), 7f * S);

        // Case ronde : anneau vide, anneau de progression, ou pastille cochée.
        var radius = MathF.Round(lineH * 0.40f);
        var center = new Vector2(MathF.Round(origin.X + Pad + radius), MathF.Round(min.Y + rowH / 2f));
        var thickness = MathF.Max(1.5f, 2f * S);
        var progress = Animate(ImGui.GetID("##anneau"), (float)entry.Count / entry.Goal, 14f);
        if (entry.Done)
        {
            drawList.AddCircleFilled(center, radius + thickness / 2f, Col(Accent), 32);
            Check(drawList, center, radius * 1.05f, Ink(Accent), thickness);
        }
        else
        {
            var track = rowHovered && !automatic ? Accent with { W = 0.55f } : new Vector4(1f, 1f, 1f, 0.28f);
            Ring(drawList, center, radius, progress, track, Accent, thickness);
        }

        // Titre, raccourci si besoin, barré une fois fait.
        var textX = center.X + radius + 9f * S;
        var textY = min.Y + MathF.Floor((rowH - lineH) / 2f);
        var maxText = origin.X + (automatic ? badgeLocal - gap : counter ? stepsLocal - gap : width - Pad) - textX;
        var title = Fit(entry.Title, maxText);
        var textColor = entry.Done ? TextDim with { W = 0.8f } : TextMain;
        Text(drawList, new Vector2(textX, textY), textColor, title, outline);
        if (entry.Done)
        {
            var strikeY = MathF.Round(textY + lineH * 0.55f);
            drawList.AddLine(new Vector2(textX, strikeY), new Vector2(textX + ImGui.CalcTextSize(title).X, strikeY),
                             Col(TextDim with { W = 0.7f }), MathF.Max(1f, S));
        }
        if (rowHovered && retainers != null)
            ImGui.SetTooltip(retainers.Value.Details);
        else if (rowHovered && automatic)
            ImGui.SetTooltip(title != entry.Title ? $"{entry.Title}\nSuivi automatique en jeu" : "Suivi automatique en jeu");
        else if (rowHovered && title != entry.Title)
            ImGui.SetTooltip(entry.Title);

        // Les objectifs automatiques portent une petite baguette à la place des boutons − et +.
        if (automatic)
            Icon(drawList, FontAwesomeIcon.Magic, origin + new Vector2(badgeLocal + small / 2f, rowH / 2f),
                 Accent with { W = 0.75f }, 0.6f);

        if (counter)
        {
            // Servants : la couleur d'accent signale des missions terminées à récupérer.
            var countColor = retainers != null ? (retainers.Value.Waiting > 0 ? Accent : TextDim)
                           : entry.Done ? Success : TextDim;
            Text(drawList, new Vector2(origin.X + countLocal, textY), countColor, countText, outline);
        }

        if (counter && !automatic)
        {
            // − et + à gauche du compteur, visibles au survol de la ligne.
            var by = y + MathF.Round((rowH - small) / 2f);
            ImGui.SetCursorPos(new Vector2(stepsLocal, by));
            if (Step("##moins", FontAwesomeIcon.Minus, small, hovered) && entry.Set(entry.Count - 1)) plugin.Save();
            ImGui.SetCursorPos(new Vector2(stepsLocal + small + gap, by));
            if (Step("##plus", FontAwesomeIcon.Plus, small, hovered) && entry.Set(entry.Count + 1)) plugin.Save();
        }

        if (clicked && !automatic)
        {
            // Un clic valide ou annule. Pour un compteur, il ajoute une unité, puis remet à zéro une fois plein.
            var target = entry.Done ? 0 : counter ? entry.Count + 1 : entry.Goal;
            if (entry.Set(target)) plugin.Save();
        }
    }

    private bool Step(string id, FontAwesomeIcon icon, float size, bool show)
    {
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(size, size));
        if (!show && !ImGui.IsItemHovered()) return false;
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, min + new Vector2(size, size), Col(hovered ? Accent with { W = 0.30f } : new Vector4(1f, 1f, 1f, 0.08f)), 6f * S);
        Icon(drawList, icon, min + new Vector2(size, size) / 2f, hovered ? TextMain : TextDim, 0.6f);
        return clicked;
    }

    private void DrawMenu(Agenda agenda)
    {
        if (openMenu)
        {
            ImGui.OpenPopup("##menuLigne");
            openMenu = false;
        }
        using var colors = ImRaii.PushColor(ImGuiCol.Text, TextMain);
        if (!ImGui.BeginPopup("##menuLigne")) return;
        var entry = agenda.Items.FirstOrDefault(x => x.Id == menuTarget);
        if (entry == null)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }
        ImGui.TextColored(TextDim, entry.Title);
        ImGui.Separator();
        if (agenda.IsAutomatic(entry))
            ImGui.TextColored(TextDim, "Suivi automatique en jeu");
        else
        {
            if (!entry.Done && ImGui.Selectable("Valider l'objectif") && entry.Set(entry.Goal)) plugin.Save();
            if (entry.Count > 0 && ImGui.Selectable("Remettre à zéro") && entry.Set(0)) plugin.Save();
        }
        if (ImGui.Selectable("Masquer cet objectif"))
        {
            entry.Hidden = true;
            plugin.Save();
        }
        ImGui.Separator();
        if (ImGui.Selectable("Gérer les objectifs")) plugin.OpenSettings(true);
        ImGui.EndPopup();
    }

    /// <summary>Résumé des servants : qui attend le joueur, et quand le prochain rentre.</summary>
    internal static (string Label, string Details, int Waiting)? RetainerSummary(Agenda agenda, DateTimeOffset now)
    {
        if (agenda.Retainers.Count == 0)
            return ("à charger", "Données des servants pas encore lues.\nUn passage à une cloche d'appel suffit.", 0);

        var ready = agenda.Retainers.Count(r => r.StatusAt(now) == RetainerStatus.Ready);
        var idle = agenda.Retainers.Count(r => r.StatusAt(now) == RetainerStatus.Idle);
        // Missions terminées sur le nombre de servants : 2/2 quand les deux ont fini.
        var label = $"{ready}/{agenda.Retainers.Count}";
        var busy = agenda.Retainers.Where(r => r.StatusAt(now) == RetainerStatus.Busy).ToList();
        var header = busy.Count > 0
            ? $"Prochain retour dans {Remaining(DateTimeOffset.FromUnixTimeSeconds(busy.Min(r => r.Complete)) - now)}\n"
            : "";

        var lines = agenda.Retainers.Select(r => r.StatusAt(now) switch
        {
            RetainerStatus.Idle => $"{r.Name} : sans mission",
            RetainerStatus.Ready => $"{r.Name} : mission terminée",
            _ => $"{r.Name} : en mission, retour dans {Remaining(DateTimeOffset.FromUnixTimeSeconds(r.Complete) - now)}",
        });
        return (label, header + string.Join("\n", lines), ready);
    }

    internal static string Remaining(TimeSpan left)
    {
        if (left.TotalHours >= 24) return $"{(int)left.TotalDays} j {left.Hours} h";
        if (left.TotalHours >= 1) return $"{(int)left.TotalHours} h {left.Minutes:00}";
        return $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min";
    }
}
