using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static DailyToDo.Ui;

namespace DailyToDo;

/// <summary>
/// Le carnet posé sur l'écran : les objectifs par rythme, et des boutons qui n'apparaissent qu'au survol.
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
    private static Vector4 Accent => Tip.Mist;

    private IDisposable? windowStyle;
    private IDisposable? windowColors;

    private float measured; // hauteur du contenu à l'image précédente, sans l'échelle de l'interface
    private bool resetPosition;
    private readonly HudTools tools = new();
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

    public void Dispose() { }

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
                             .Push(ImGuiCol.Header, Hover)
                             .Push(ImGuiCol.HeaderHovered, Hover)
                             .Push(ImGuiCol.HeaderActive, Hover)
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

    /// <summary>Inter normale à la taille choisie : le texte du HUD, de ses infobulles et de ses menus.</summary>
    private IFontHandle? Font() => Tip.Fonts.Get(true, MathF.Round(Math.Clamp(Cfg.FontSize, 12f, 26f)));

    /// <summary>Intensité du contour du texte, réglée par le joueur comme dans BetterChat.</summary>
    private float Outline => Cfg.TextOutline ? Math.Clamp(Cfg.OutlineStrength, 0f, 1f) : 0f;

    public override void Draw()
    {
        var agenda = plugin.Current;
        if (agenda == null) return;
        var now = DateTimeOffset.UtcNow;
        if (agenda.Refresh(now)) plugin.Save();

        var handle = Font();
        using (handle != null ? handle.Push() : null)
        {
            tools.Update();
            var y = Cfg.HudCollapsed ? DrawSummary(agenda) : DrawBody(agenda, now, Edge);
            measured = MathF.Ceiling(y / S);
            DrawTools();
            DrawMenu(agenda);
        }

        // Dessins placés avec SetCursorPos : un élément final valide la mise en page pour ImGui.
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.Dummy(Vector2.One);
    }

    /// <summary>Une mesure pensée pour un texte de 13 px, à l'échelle du texte du HUD.</summary>
    private static float U(float value) => Tip.U(value);

    /// <summary>Marge du contenu : titres de catégorie, cases et boutons − et +.</summary>
    private static float Inner => U(12f);

    /// <summary>Côté des cases carrées des lignes.</summary>
    private static float MarkSize => MathF.Round(ImGui.GetFontSize() * 0.72f);

    /// <summary>Haut de la case dans sa ligne, centrée sur le nom. Un pixel entier, le même où que soit le HUD.</summary>
    private static float MarkTop(float rowH, float lineH) =>
        MathF.Floor(MathF.Floor((rowH - lineH) / 2f) + CapMiddle() - MarkSize / 2f + 0.5f);

    /// <summary>Début du dessin des noms d'objectifs, depuis le bord gauche du HUD.</summary>
    private static float TextColumn => Inner + MarkSize + U(10f);

    /// <summary>La case « ⋯ » et son menu, dans le coin en haut à droite.</summary>
    private void DrawTools() =>
        tools.Draw(Edge, Cfg.HudCollapsed, Cfg.HudLocked,
            () => { Cfg.HudCollapsed = !Cfg.HudCollapsed; plugin.Save(); },
            () => { Cfg.HudLocked = !Cfg.HudLocked; plugin.Save(); },
            plugin.ToggleHud, plugin.ToggleSettings);

    /// <summary>Le contour du HUD occupe un pixel sur chaque bord : le contenu commence juste à l'intérieur.</summary>
    private float Edge => Cfg.HudBorder ? 1f : 0f;

    /// <summary>Une bande un peu plus claire, d'un bord à l'autre : un nom à gauche, un compte à droite. Renvoie sa hauteur.</summary>
    private float Band(float y, string label, string count, bool ruleAbove, bool summary = false)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        // Replié, la bande est tout le HUD : texte à sa taille normale, même hauteur que BigBrother replié ou vide.
        var height = summary ? HudTools.Bar : MathF.Round(ImGui.GetTextLineHeight() * 0.85f) + U(8f);
        var reserve = tools.Reserve(y, Edge);
        var min = new Vector2(origin.X + Edge, MathF.Round(origin.Y + y));
        var max = new Vector2(origin.X + width - Edge, min.Y + height);
        // Replié, pas de voile : le même fond que BigBrother et Pomme.
        if (!summary)
            Tip.Fill(drawList, min, max, Tip.Band);
        if (ruleAbove)
            drawList.AddRectFilled(min, new Vector2(max.X, min.Y + 1f), Col(Tip.Rule));
        using (Tip.Fonts.Push(true, summary ? ImGui.GetFontSize() : MathF.Round(ImGui.GetFontSize() * 0.85f)))
        {
            var textY = min.Y + height / 2f - CapMiddle();
            Text(drawList, new Vector2(origin.X + Inner - InkLeft(label), textY), TextDim, label, Outline);
            Text(drawList, new Vector2(origin.X + width - (reserve > 0f ? reserve + U(8f) : Inner) - ImGui.CalcTextSize(count).X, textY), TextDim, count, Outline);
        }
        return height;
    }

    // Ce que montre le HUD, refait seulement quand un objectif change : rien n'est recalculé d'une image à l'autre.
    private sealed record Section(Cycle Cycle, Entry[] Rows, string Label, string Count);

    private int viewKey;
    private Section[]? sections;
    private int visibleCount;
    private string summary = "";

    private Section[] View(Agenda agenda)
    {
        var hash = new HashCode();
        hash.Add(RuntimeHelpers.GetHashCode(agenda));
        hash.Add(agenda.HideDone);
        foreach (var x in agenda.Items)
        {
            hash.Add(RuntimeHelpers.GetHashCode(x));
            hash.Add(x.Count);
            hash.Add(x.Goal);
            hash.Add(x.Hidden);
            hash.Add((int)x.Cycle);
        }
        var key = hash.ToHashCode();
        if (sections != null && key == viewKey) return sections;

        viewKey = key;
        var shown = agenda.Items.Where(x => !x.Hidden).ToList();
        visibleCount = shown.Count;
        summary = $"{shown.Count(x => x.Done)}/{shown.Count}";
        return sections = Enum.GetValues<Cycle>()
            .Select(c => (Cycle: c, All: shown.Where(x => x.Cycle == c).ToArray()))
            .Select(g => new Section(g.Cycle, g.All.Where(x => !(agenda.HideDone && x.Done)).ToArray(), Labels[(int)g.Cycle].ToLowerInvariant(),
                                     $"{g.All.Count(x => x.Done)}/{g.All.Length}"))
            .Where(s => s.Rows.Length > 0)
            .ToArray();
    }

    /// <summary>HUD replié : une seule bande, avec le nombre d'objectifs faits.</summary>
    private float DrawSummary(Agenda agenda)
    {
        View(agenda);
        return Edge * 2f + Band(Edge, Cfg.HudCollapsed ? "Objectifs" : "tout est fait", summary, false, true);
    }

    private float DrawBody(Agenda agenda, DateTimeOffset now, float y)
    {
        var drawList = ImGui.GetWindowDrawList();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var rowH = MathF.Round(lineH + U(9f));
        var limit = ImGuiHelpers.MainViewport.Size.Y * 0.8f - rowH * 2f;
        var outline = Outline;
        var hiddenRows = 0;
        var time = ImGui.GetTime();
        var origin = ImGui.GetWindowPos();

        var groups = View(agenda);
        if (groups.Length == 0 && visibleCount > 0)
        {
            // Tout est fait et les tâches terminées sont masquées : le HUD se réduit à une bande.
            return DrawSummary(agenda);
        }

        // Avec les catégories, la première bande touche le haut du HUD. Sans elles, les lignes sont centrées : autant
        // de vide au-dessus de la première case que sous la dernière, contour non compris.
        var bottom = U(8f);
        if (!Cfg.ShowCategories)
        {
            var spare = U(4f) + U(8f);
            var above = MarkTop(rowH, lineH);
            var below = rowH - MarkSize - above;
            var top = MathF.Floor((spare - Edge + below - above) / 2f);
            y += top;
            bottom = spare - top;
        }
        var first = true;

        foreach (var (cycle, rows, label, count) in groups)
        {
            if (y > limit)
            {
                hiddenRows += rows.Length;
                continue;
            }

            // Titre du rythme : une bande un peu plus claire, le nom à gauche et l'avancement de la catégorie à droite.
            if (Cfg.ShowCategories)
            {
                if (!first) y += U(4f);
                var bandH = Band(y, label, count, !first);
                var bandMin = origin + new Vector2(Edge, y);
                var bandMax = origin + new Vector2(width - Edge - tools.Reserve(y, Edge), y + bandH);

                // L'échéance n'est pas écrite : elle s'affiche au survol de la bande.
                if (cycle != Cycle.Once && ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(bandMin, bandMax, true))
                {
                    var next = Clock.Next(cycle, now);
                    using (Tip.Begin())
                    {
                        Tip.Title(Labels[(int)cycle]);
                        Tip.Line(FontAwesomeIcon.Clock, Tip.Dim, $"Renouvellement dans {Remaining(next - now)}");
                    }
                }
                y += bandH + U(2f);
            }
            first = false;

            foreach (var entry in rows)
            {
                if (y > limit)
                {
                    hiddenRows++;
                    continue;
                }
                ImGui.PushID(entry.Id);
                // Une ligne touchée par la case « ⋯ » lui laisse la place.
                DrawRow(entry, agenda.IsAutomatic(entry), y, width - tools.Reserve(y, Edge), rowH, time, outline);
                ImGui.PopID();
                y += rowH;
            }
        }

        if (hiddenRows > 0)
        {
            ImGui.SetCursorPos(new Vector2(0f, y + U(2f)));
            var more = hiddenRows == 1 ? "et 1 autre objectif" : $"et {hiddenRows} autres objectifs";
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Inner - InkLeft(more), 0f), TextDim, more, outline);
            y += lineH + U(4f);
        }

        if (visibleCount == 0)
        {
            y += U(4f);
            ImGui.SetCursorPos(new Vector2(0f, y));
            const string empty = "Aucun objectif affiché.";
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Inner - InkLeft(empty), 0f), TextDim, empty, outline);
            y += lineH + U(6f);
            ImGui.SetCursorPos(new Vector2(Inner, y));
            if (Button("##gerer", "Gérer les objectifs", Accent))
                plugin.OpenSettings(true);
            y += ImGui.GetFrameHeight() + U(4f);
        }

        return y + bottom;
    }

    private void DrawRow(Entry entry, bool automatic, float y, float width, float rowH, double time, float outline)
    {
        var drawList = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var counter = entry.Goal > 1;
        var small = MathF.Min(MathF.Round(lineH + U(2f)), rowH); // cases − et +
        var gap = U(4f);

        // Axe de la ligne : le centre visuel du nom. La case et les boutons − et + se centrent dessus.
        var textLocal = MathF.Floor((rowH - lineH) / 2f);
        var axisLocal = textLocal + CapMiddle();

        // − et + collés à la marge droite ; la zone cliquable de la ligne s'arrête avant eux.
        var plusLocal = MathF.Round(width - Inner - small);
        var stepsLocal = plusLocal - gap - small;
        var rowRight = automatic || !counter ? width : stepsLocal - gap;

        ImGui.SetCursorPos(new Vector2(0f, y));
        var min = ImGui.GetCursorScreenPos();
        var origin = min;
        var clicked = ImGui.InvisibleButton("##ligne", new Vector2(MathF.Max(10f, rowRight), rowH));
        var rowHovered = ImGui.IsItemHovered();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
        {
            // Ouvert hors de la ligne : sous son identifiant, le menu ne serait pas retrouvé par BeginPopup.
            menuTarget = entry.Id;
            openMenu = true;
        }

        var fullMax = origin + new Vector2(width, rowH);
        var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(min, fullMax, true);

        // Un objectif qui avance (à la main ou détecté en jeu) s'éclaire un instant.
        if (lastCounts.TryGetValue(entry.Id, out var last) && entry.Count > last)
            flashes[entry.Id] = time;
        lastCounts[entry.Id] = entry.Count;
        if (flashes.TryGetValue(entry.Id, out var at))
        {
            var age = (float)(time - at);
            if (age < 1.2f)
                Tip.Fill(drawList, min, fullMax, Tip.Mist with { W = 0.14f * (1f - age / 1.2f) });
            else
                flashes.Remove(entry.Id);
        }
        // Toutes les lignes, même celles que le jeu coche seul : elles ont une infobulle et un menu.
        if (hovered)
            Tip.Fill(drawList, min, fullMax, Hover);

        // Case carrée : cadre, remplissage selon l'avancement, pleine une fois faite, ambre si elle attend une action.
        var center = new Vector2(origin.X + Inner + MarkSize / 2f, min.Y + MarkTop(rowH, lineH) + MarkSize / 2f);
        var progress = Animate(ImGui.GetID("##case"), (float)entry.Count / entry.Goal, 14f);
        Mark(drawList, center, MarkSize, progress, entry.Done, Alert(entry), rowHovered && !automatic);

        // Servants à relancer : une étiquette ambre à droite de la ligne.
        var tagW = 0f;
        if (AlertText(entry) is { } tag)
            using (Tip.Fonts.Push(true, MathF.Round(ImGui.GetFontSize() * 0.85f)))
                tagW = AlertTag(drawList, origin.X + width - Inner, min.Y + axisLocal, tag) + gap * 2f;

        // Titre, raccourci si besoin ; gris, fin et barré une fois fait.
        var textX = origin.X + TextColumn;
        var textY = min.Y + textLocal;
        var maxText = origin.X + (counter && !automatic ? stepsLocal - gap : width - Inner) - tagW - textX;
        using (entry.Done ? Tip.Fonts.Push(false, ImGui.GetFontSize()) : null)
        {
            var inkLeft = InkLeft(entry.Title);
            var title = Fit(entry.Title, maxText + inkLeft);
            Text(drawList, new Vector2(textX - inkLeft, textY), entry.Done ? TextDim : TextMain, title, outline);
            if (entry.Done)
            {
                // Trait barrant à mi-hauteur des minuscules (moins la moitié de son épaisseur), du début à la fin du dessin du texte.
                var strikeY = MathF.Round(textY + LowerMiddle() - 0.5f);
                drawList.AddRectFilled(new Vector2(textX, strikeY),
                                       new Vector2(textX - inkLeft + ImGui.CalcTextSize(title).X, strikeY + 1f),
                                       Col(TextDim));
            }
        }
        if (rowHovered)
            RowTooltip(entry, automatic);

        if (counter && !automatic)
        {
            // − et + contre la marge droite, visibles au survol de la ligne.
            var by = y + MathF.Round(axisLocal - small / 2f);
            var stepPx = MathF.Round(ImGui.GetFontSize() * 0.6f);
            ImGui.SetCursorPos(new Vector2(stepsLocal, by));
            if (Step("##moins", FontAwesomeIcon.Minus, small, hovered, stepPx) && entry.Set(entry.Count - 1)) plugin.Save();
            ImGui.SetCursorPos(new Vector2(plusLocal, by));
            if (Step("##plus", FontAwesomeIcon.Plus, small, hovered, stepPx) && entry.Set(entry.Count + 1)) plugin.Save();
        }

        if (clicked && !automatic)
        {
            // Un clic valide ou annule. Pour un compteur, il ajoute une unité, puis remet à zéro une fois plein.
            var target = entry.Done ? 0 : counter ? entry.Count + 1 : entry.Goal;
            if (entry.Set(target)) plugin.Save();
        }
    }

    /// <summary>Un objectif qui attend une action précise : un servant revenu ou sans mission.</summary>
    private bool Alert(Entry entry)
    {
        var agenda = plugin.Current;
        if (agenda == null || entry.Done || entry.Id != Agenda.RetainersId) return false;
        var now = DateTimeOffset.UtcNow;
        foreach (var r in agenda.Retainers)
            if (r.StatusAt(now) != RetainerStatus.Busy)
                return true;
        return false;
    }

    /// <summary>Ce qu'il y a à faire avec les servants (« 2 prêts », « 1 libre »), ou null s'ils sont tous en mission.</summary>
    private string? AlertText(Entry entry)
    {
        var agenda = plugin.Current;
        if (agenda == null || entry.Done || entry.Id != Agenda.RetainersId) return null;
        var now = DateTimeOffset.UtcNow;
        int ready = 0, idle = 0;
        foreach (var r in agenda.Retainers)
        {
            var status = r.StatusAt(now);
            if (status == RetainerStatus.Ready) ready++;
            else if (status == RetainerStatus.Idle) idle++;
        }
        if (alertFor != (ready, idle))
        {
            alertFor = (ready, idle);
            alertText = ready > 0 ? ready == 1 ? "1 prêt" : $"{ready} prêts"
                : idle == 0 ? null : idle == 1 ? "1 libre" : $"{idle} libres";
        }
        return alertText;
    }

    private (int Ready, int Idle) alertFor = (-1, -1);
    private string? alertText;

    /// <summary>Case − ou + : un filet, éclairée au survol.</summary>
    private static bool Step(string id, FontAwesomeIcon icon, float size, bool show, float px)
    {
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(size, size));
        if (!show && !ImGui.IsItemHovered()) return false;
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        var max = min + new Vector2(size, size);
        if (hovered)
            drawList.AddRectFilled(min, max, Col(Hover), Tip.CheckRadius);
        drawList.AddRect(min, max, Col(hovered ? Tip.Mist with { W = 0.6f } : Tip.Rule), Tip.CheckRadius, ImDrawFlags.None, 1f);
        DrawIcon(drawList, icon, (min + max) / 2f, hovered ? TextMain : TextDim, px);
        return clicked;
    }

    private void DrawMenu(Agenda agenda)
    {
        if (openMenu)
        {
            ImGui.OpenPopup("##menuLigne");
            openMenu = false;
        }
        if (!Tip.BeginMenu("##menuLigne")) return;
        var entry = agenda.Items.FirstOrDefault(x => x.Id == menuTarget);
        if (entry == null)
        {
            ImGui.CloseCurrentPopup();
            Tip.EndMenu();
            return;
        }
        Tip.MenuTitle(entry.Title);
        Tip.MenuSeparator();
        if (!agenda.IsAutomatic(entry))
        {
            if (!entry.Done && Tip.MenuItem("Valider l'objectif", FontAwesomeIcon.CheckCircle) && entry.Set(entry.Goal)) plugin.Save();
            if (entry.Count > 0 && Tip.MenuItem("Remettre à zéro", FontAwesomeIcon.Undo) && entry.Set(0)) plugin.Save();
        }
        if (Tip.MenuItem("Masquer cet objectif", FontAwesomeIcon.EyeSlash))
        {
            entry.Hidden = true;
            plugin.Save();
        }
        if (Tip.MenuItem("Gérer les objectifs", FontAwesomeIcon.SlidersH)) plugin.OpenSettings(true);
        Tip.EndMenu();
    }

    /// <summary>Infobulle d'une ligne, au style de BetterChat : tous les chiffres sont ici, pas sur le HUD.</summary>
    private void RowTooltip(Entry entry, bool automatic)
    {
        var agenda = plugin.Current!;
        var now = DateTimeOffset.UtcNow;
        using var tip = Tip.Begin();
        Tip.Title(entry.Title);

        var retainers = automatic && entry.Id == Agenda.RetainersId;
        if (retainers)
        {
            // Servants : la coche « Fait » quand tous sont en mission, une ligne par servant, l'échéance à part.
            if (entry.Done)
                Tip.Line(FontAwesomeIcon.Check, Tip.Good, "Fait");
            RetainerLines(agenda, now, entry.Done);
            if (entry.Cycle != Cycle.Once)
            {
                var next = Clock.Next(entry.Cycle, now);
                Tip.Line(FontAwesomeIcon.Clock, Tip.Dim, $"Renouvellement dans {Remaining(next - now)}");
            }
        }
        else
        {
            // Une seule ligne : l'avancement, puis l'échéance (« 0/3 · Renouvellement dans 20 h 20 »).
            string? due = null;
            if (entry.Id == Agenda.TreasureId && agenda.TreasureReady is { } ready && ready > now)
                due = $"Nouvelle carte dans {Remaining(ready - now)}";
            else if (entry.Cycle != Cycle.Once)
                due = $"Renouvellement dans {Remaining(Clock.Next(entry.Cycle, now) - now)}";
            var suffix = due == null ? "" : $" · {due}";

            if (entry.Done)
                Tip.Line(FontAwesomeIcon.Check, Tip.Good, $"Fait{suffix}");
            else if (entry.Goal > 1)
                Tip.Line(FontAwesomeIcon.Tasks, Tip.Dim, $"{entry.Count}/{entry.Goal}{suffix}");
            else
                Tip.Line(FontAwesomeIcon.Circle, Tip.Dim, $"À faire{suffix}");
        }

        // Ni suivi automatique ni aide des clics : l'infobulle ne donne que l'état de l'objectif.
    }

    /// <summary>Une ligne par servant : mission terminée, sans mission, ou en mission avec le temps restant.</summary>
    private static void RetainerLines(Agenda agenda, DateTimeOffset now, bool done)
    {
        if (agenda.Retainers.Count == 0)
        {
            Tip.Note("Données des servants pas encore lues.");
            Tip.Note("Un passage à une cloche d'appel suffit.");
            return;
        }

        var ready = agenda.Retainers.Count(r => r.StatusAt(now) == RetainerStatus.Ready);
        if (!done)
            Tip.Line(FontAwesomeIcon.Tasks, ready > 0 ? Tip.Amber : Tip.Dim, $"{ready}/{agenda.Retainers.Count}",
                 ready == 0 ? "aucune mission terminée" : ready == 1 ? "mission terminée" : "missions terminées");
        foreach (var r in agenda.Retainers)
        {
            switch (r.StatusAt(now))
            {
                case RetainerStatus.Ready:
                    Tip.Line(FontAwesomeIcon.ExclamationTriangle, Tip.Amber, r.Name, "mission terminée");
                    break;
                case RetainerStatus.Idle:
                    Tip.Line(FontAwesomeIcon.ExclamationTriangle, Tip.Amber, r.Name, "sans mission");
                    break;
                default:
                    Tip.Line(FontAwesomeIcon.HourglassHalf, Tip.Dim, r.Name,
                             $"retour dans {Remaining(DateTimeOffset.FromUnixTimeSeconds(r.Complete) - now)}");
                    break;
            }
        }
    }

    internal static string Remaining(TimeSpan left)
    {
        if (left.TotalHours >= 24) return $"{(int)left.TotalDays} j {left.Hours} h";
        if (left.TotalHours >= 1) return $"{(int)left.TotalHours} h {left.Minutes:00}";
        return $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min";
    }
}
