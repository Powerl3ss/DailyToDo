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
    private static Vector4 Accent => Tip.Mist;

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
                             .Push(ImGuiCol.Header, Hover)
                             .Push(ImGuiCol.HeaderHovered, Hover)
                             .Push(ImGuiCol.HeaderActive, Hover)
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

    /// <summary>Inter normale à la taille choisie : le texte du HUD, de ses infobulles et de ses menus.</summary>
    private IFontHandle? Font() => Tip.Fonts.Get(true, MathF.Round(Math.Clamp(Cfg.FontSize, 12f, 26f)));

    /// <summary>Taille des icônes de l'en-tête et des boutons − et + : 90 % de leur taille native, la même dans tous les plugins.</summary>
    private const float IconScale = 0.9f;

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

    /// <summary>Une mesure pensée pour un texte de 13 px, à l'échelle du texte du HUD.</summary>
    private static float U(float value) => Tip.U(value);

    /// <summary>Marge du contenu : titres de catégorie, cases et boutons − et +.</summary>
    private static float Inner => U(12f);

    /// <summary>Côté des cases carrées des lignes.</summary>
    private static float MarkSize => MathF.Round(ImGui.GetFontSize() * 0.72f);

    /// <summary>Début du dessin des noms d'objectifs, depuis le bord gauche du HUD.</summary>
    private static float TextColumn => Inner + MarkSize + U(10f);

    /// <summary>
    /// En-tête : une rangée de cases carrées collées au bord droit, séparées par des filets verticaux, et un filet sous
    /// toute la largeur. De droite à gauche : réglages, masquer, verrou (inversé quand il est mis), repli. L'espace
    /// libre à gauche sert à déplacer le HUD.
    /// </summary>
    private float DrawHeader(Agenda agenda)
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
            // Filet vertical à gauche de chaque case.
            drawList.AddRectFilled(origin + new Vector2(x - 1f, b), origin + new Vector2(x, b + cell), rule);
            x -= cell + 1f;
        }

        Cell("##reglages", FontAwesomeIcon.Cog, false, plugin.ToggleSettings);
        Cell("##masquer", FontAwesomeIcon.EyeSlash, false, plugin.ToggleHud);
        Cell("##verrou", FontAwesomeIcon.Thumbtack, Cfg.HudLocked, () => { Cfg.HudLocked = !Cfg.HudLocked; plugin.Save(); });
        Cell("##repli", Cfg.HudCollapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp, false,
             () => { Cfg.HudCollapsed = !Cfg.HudCollapsed; plugin.Save(); });

        // Filet sous l'en-tête, sur toute la largeur (sauf HUD replié : le cadre suffit).
        if (!Cfg.HudCollapsed)
            drawList.AddRectFilled(origin + new Vector2(0f, b + cell), origin + new Vector2(width, b + cell + 1f), rule);
        return b + cell + 1f;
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

        var groups = Enum.GetValues<Cycle>()
            .Select(c => (Cycle: c, Rows: agenda.Items.Where(x => x.Cycle == c && !x.Hidden && !(agenda.HideDone && x.Done)).ToArray()))
            .Where(g => g.Rows.Length > 0)
            .ToList();
        var visible = agenda.Items.Where(x => !x.Hidden).ToList();
        if (groups.Count == 0 && visible.Count > 0)
        {
            // Tout est fait et les tâches terminées sont masquées : le HUD se réduit à son en-tête.
            return y;
        }

        // Avec les catégories, la première bande touche l'en-tête.
        if (!Cfg.ShowCategories) y += U(4f);
        var first = true;

        foreach (var (cycle, rows) in groups)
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
                var edge = Cfg.HudBorder ? 1f : 0f;
                var bandH = MathF.Round(lineH * 0.85f) + U(8f);
                var bandMin = new Vector2(origin.X + edge, MathF.Round(origin.Y + y));
                var bandMax = new Vector2(origin.X + width - edge, bandMin.Y + bandH);
                drawList.AddRectFilled(bandMin, bandMax, Col(Tip.Mist with { W = 0.06f }));
                if (!first)
                    drawList.AddRectFilled(bandMin, new Vector2(bandMax.X, bandMin.Y + 1f), Col(Tip.Rule));

                var all = agenda.Items.Where(x => x.Cycle == cycle && !x.Hidden).ToList();
                var labelText = Labels[(int)cycle].ToLowerInvariant();
                var countText = $"{all.Count(x => x.Done)}/{all.Count}";
                using (Tip.Fonts.Push(true, MathF.Round(ImGui.GetFontSize() * 0.85f)))
                {
                    var textY = bandMin.Y + bandH / 2f - CapMiddle();
                    Text(drawList, new Vector2(origin.X + Inner - InkLeft(labelText), textY), TextDim, labelText, outline);
                    Text(drawList, new Vector2(origin.X + width - Inner - ImGui.CalcTextSize(countText).X, textY), TextDim, countText, outline);
                }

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
                DrawRow(entry, agenda.IsAutomatic(entry), y, width, rowH, time, outline);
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

        if (visible.Count == 0)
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

        return y + U(8f);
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
                drawList.AddRectFilled(min, fullMax, Col(Tip.Mist with { W = 0.14f * (1f - age / 1.2f) }));
            else
                flashes.Remove(entry.Id);
        }
        if (hovered && !automatic)
            drawList.AddRectFilled(min, fullMax, Col(Hover));

        // Case carrée : cadre, remplissage selon l'avancement, pleine une fois faite, ambre si elle attend une action.
        var center = new Vector2(origin.X + Inner + MarkSize / 2f, MathF.Round(min.Y + axisLocal));
        var progress = Animate(ImGui.GetID("##case"), (float)entry.Count / entry.Goal, 14f);
        Mark(drawList, center, MarkSize, progress, entry.Done, Alert(entry), rowHovered && !automatic);

        // Servants à relancer : une étiquette ambre à droite de la ligne.
        var tagW = 0f;
        if (AlertText(entry) is { } alertText)
            using (Tip.Fonts.Push(true, MathF.Round(ImGui.GetFontSize() * 0.85f)))
                tagW = AlertTag(drawList, origin.X + width - Inner, min.Y + axisLocal, alertText) + gap * 2f;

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
                // Trait barrant à mi-hauteur des minuscules, du début à la fin du dessin du texte.
                var strikeY = MathF.Round(textY + LowerMiddle());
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
        return agenda.Retainers.Any(r => r.StatusAt(now) != RetainerStatus.Busy);
    }

    /// <summary>Ce qu'il y a à faire avec les servants (« 2 prêts », « 1 libre »), ou null s'ils sont tous en mission.</summary>
    private string? AlertText(Entry entry)
    {
        var agenda = plugin.Current;
        if (agenda == null || entry.Done || entry.Id != Agenda.RetainersId) return null;
        var now = DateTimeOffset.UtcNow;
        var ready = agenda.Retainers.Count(r => r.StatusAt(now) == RetainerStatus.Ready);
        if (ready > 0) return ready == 1 ? "1 prêt" : $"{ready} prêts";
        var idle = agenda.Retainers.Count(r => r.StatusAt(now) == RetainerStatus.Idle);
        return idle == 0 ? null : idle == 1 ? "1 libre" : $"{idle} libres";
    }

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
            drawList.AddRectFilled(min, max, Col(Hover));
        drawList.AddRect(min, max, Col(hovered ? Tip.Mist with { W = 0.6f } : Tip.Rule), 0f, ImDrawFlags.None, 1f);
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
