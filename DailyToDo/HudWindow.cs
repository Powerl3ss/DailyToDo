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

    /// <summary>Taille des icônes réglée par le joueur, de 60 à 160 % de leur taille native.</summary>
    private float IconScale => Math.Clamp(Cfg.IconScale, 60f, 160f) / 100f;

    /// <summary>Intensité du contour du texte, réglée par le joueur comme dans BetterChat.</summary>
    private float Outline => Cfg.TextOutline ? Math.Clamp(Cfg.OutlineStrength, 0f, 1f) : 0f;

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

    /// <summary>Marge de la fenêtre : titre de l'en-tête, icônes de droite et bords du panneau des objectifs.</summary>
    private static float Edge => 10f * S;

    /// <summary>Marge du contenu dans le panneau : titres de catégorie, anneaux et boutons − et +.</summary>
    private static float Inner => Edge + 8f * S;

    /// <summary>Rayon des anneaux des lignes.</summary>
    private static float RingRadius => MathF.Round(ImGui.GetTextLineHeight() * 0.40f);

    /// <summary>Colonne des anneaux, au début du panneau, chacun centré dedans.</summary>
    private static float MarkColumn => RingRadius * 2f + 2f * S;

    /// <summary>Début du dessin des noms d'objectifs, depuis le bord gauche du HUD.</summary>
    private static float TextColumn => Inner + MarkColumn + 9f * S;

    private float panelBottom; // bas du panneau à l'image précédente, pour dessiner son fond avant son contenu

    private float DrawHeader(Agenda agenda)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        // Icônes à la taille réglée (100 % = taille native). Boutons et écart identiques à la barre d'onglets de
        // BetterChat : la hauteur d'une ligne plus 8 px (agrandie avec les icônes), 2 px entre deux boutons, et un
        // en-tête de 6 px plus haut que les boutons.
        var iconPx = MathF.Round(NativeIconPx() * IconScale);
        var button = MathF.Round(lineH * MathF.Max(1f, IconScale) + 8f * S);
        var buttonGap = 2f * S;
        var headerH = MathF.Round(MathF.Max(lineH + 14f * S, button + 6f * S));

        // Axe de l'en-tête : le centre visuel du titre. Pastille, icônes et boutons se centrent dessus.
        var textLocal = MathF.Floor((headerH - lineH) / 2f);
        var axis = textLocal + CapMiddle();

        // Icônes sans fond au repos, espacées comme dans BetterChat : de droite à gauche réglages, masquer, verrou,
        // repli. Le dessin de la roue s'arrête sur la marge, comme le panneau en dessous.
        var buttonY = MathF.Round(axis - button / 2f);
        var x = MathF.Round(width - Edge - IconInkWidth(FontAwesomeIcon.Cog, iconPx) / 2f - button / 2f);
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##reglages", FontAwesomeIcon.Cog, button, Accent, brightIdle: Cfg.TextOutline, px: iconPx))
            plugin.ToggleSettings();
        x -= button + buttonGap;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##masquer", FontAwesomeIcon.EyeSlash, button, Accent, brightIdle: Cfg.TextOutline, px: iconPx))
            plugin.ToggleHud();
        x -= button + buttonGap;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##verrou", FontAwesomeIcon.Thumbtack, button, Accent, Cfg.HudLocked, brightIdle: Cfg.TextOutline, px: iconPx))
        {
            Cfg.HudLocked = !Cfg.HudLocked;
            plugin.Save();
        }
        x -= button + buttonGap;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##repli", Cfg.HudCollapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp, button, Accent,
                       brightIdle: Cfg.TextOutline, px: iconPx))
        {
            Cfg.HudCollapsed = !Cfg.HudCollapsed;
            plugin.Save();
        }

        // Titre aligné sur le contenu du panneau, puis, si l'option est active, une pastille d'état sans chiffre : « En cours » ou « Terminé ».
        // L'espace libre de l'en-tête sert à déplacer le HUD.
        var textY = origin.Y + textLocal;
        drawList.PushClipRect(origin, origin + new Vector2(x - 4f * S, headerH), true);
        const string title = "Objectifs";
        // Le titre commence là où commence le contenu du panneau (titres de catégorie, anneaux), comme dans BetterChat.
        var titleX = origin.X + Inner - InkLeft(title);
        Text(drawList, new Vector2(titleX, textY), TextMain, title, Outline);

        var visible = agenda.Items.Where(e => !e.Hidden).ToList();
        if (Cfg.ShowStatus && visible.Count > 0)
        {
            var done = visible.All(e => e.Done);
            var label = done ? "Terminé" : "En cours";
            var dotColor = done ? Success : Accent;
            var dot = MathF.Max(2f, MathF.Round(3f * S));
            var padX = MathF.Round(7f * S);
            var pillH = MathF.Round(lineH + 2f * S);
            var labelW = ImGui.CalcTextSize(label).X;
            var pillMin = new Vector2(MathF.Round(titleX + ImGui.CalcTextSize(title).X + 8f * S), MathF.Round(origin.Y + axis - pillH / 2f));
            var pillMax = pillMin + new Vector2(padX + dot * 2f + 5f * S + labelW + padX, pillH);
            drawList.AddRectFilled(pillMin, pillMax, Col(new Vector4(1f, 1f, 1f, 0.07f)), pillH / 2f);
            drawList.AddRect(pillMin, pillMax, Col(new Vector4(1f, 1f, 1f, 0.10f)), pillH / 2f, ImDrawFlags.None, 1f);
            drawList.AddCircleFilled(new Vector2(pillMin.X + padX + dot, MathF.Round(origin.Y + axis)), dot, Col(dotColor), 16);
            var labelX = pillMin.X + padX + dot * 2f + 5f * S;
            Text(drawList, new Vector2(labelX - InkLeft(label), textY), TextDim, label, Outline);
        }
        drawList.PopClipRect();

        return headerH;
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
            panelBottom = 0f;
            return y;
        }

        // Panneau encadré qui regroupe la liste, entre les marges de la fenêtre. Son fond suit l'opacité réglée
        // (il disparaît avec un HUD transparent) ; son contour suit l'option « Contour du HUD ». Il est dessiné
        // avec la hauteur de l'image précédente, avant son contenu.
        var panelTop = y;
        if (panelBottom > panelTop)
        {
            var pMin = origin + new Vector2(Edge, panelTop);
            var pMax = origin + new Vector2(width - Edge, panelBottom);
            var opacity = Math.Clamp(Cfg.HudOpacity, 0f, 1f);
            drawList.AddRectFilled(pMin, pMax, Col(new Vector4(1f, 1f, 1f, 0.045f * opacity)), 8f * S);
            if (Cfg.HudBorder)
                drawList.AddRect(pMin, pMax, Col(new Vector4(1f, 1f, 1f, 0.10f)), 8f * S, ImDrawFlags.None, 1f);
        }
        y += 4f * S;
        var first = true;

        foreach (var (cycle, rows) in groups)
        {

            if (y > limit)
            {
                hiddenRows += rows.Length;
                continue;
            }

            // Titre du rythme, discret, sauf si les catégories sont masquées.
            if (Cfg.ShowCategories)
            {
                y += first ? 3f * S : 7f * S;
                ImGui.SetCursorPos(new Vector2(0f, y));
                var labelText = Labels[(int)cycle].ToUpperInvariant();
                var labelPos = ImGui.GetCursorScreenPos() + new Vector2(Inner, 0f);
                Text(drawList, labelPos - new Vector2(InkLeft(labelText), 0f), TextDim, labelText, outline);
                // L'échéance n'est plus écrite : elle s'affiche au survol du titre de la catégorie.
                if (cycle != Cycle.Once && ImGui.IsWindowHovered() &&
                    ImGui.IsMouseHoveringRect(labelPos - new Vector2(Inner - Edge, 0f), labelPos + new Vector2(width - Inner - Edge, lineH), true))
                {
                    var next = Clock.Next(cycle, now);
                    using (Tip.Begin())
                    {
                        Tip.Title(Labels[(int)cycle]);
                        Tip.Line(FontAwesomeIcon.Clock, Accent, $"Renouvellement dans {Remaining(next - now)}",
                                 $"le {next.ToLocalTime():dd/MM} à {next.ToLocalTime():HH:mm}");
                    }
                }
                y += lineH + 3f * S;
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
            ImGui.SetCursorPos(new Vector2(0f, y + 2f * S));
            var more = hiddenRows == 1 ? "et 1 autre objectif" : $"et {hiddenRows} autres objectifs";
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Inner - InkLeft(more), 0f), TextDim, more, outline);
            y += lineH + 4f * S;
        }

        if (visible.Count == 0)
        {
            y += 4f * S;
            ImGui.SetCursorPos(new Vector2(0f, y));
            const string empty = "Aucun objectif affiché.";
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Inner - InkLeft(empty), 0f), TextDim, empty, outline);
            y += lineH + 6f * S;
            ImGui.SetCursorPos(new Vector2(Inner, y));
            if (Button("##gerer", "Gérer les objectifs", Accent))
                plugin.OpenSettings(true);
            y += ImGui.GetFrameHeight() + 4f * S;
        }

        // Bas du panneau, puis la marge de la fenêtre.
        panelBottom = y + 4f * S;
        return panelBottom + Edge;
    }

    private void DrawRow(Entry entry, bool automatic, float y, float width, float rowH, double time, float outline)
    {
        var drawList = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var counter = entry.Goal > 1;
        var rowSmall = MathF.Round(lineH + 2f * S);
        var small = MathF.Min(MathF.Round(rowSmall * MathF.Max(1f, IconScale)), rowH); // boutons − et +
        var gap = 4f * S;

        // Axe de la ligne : le centre visuel du nom. L'anneau et les boutons − et + se centrent dessus.
        var textLocal = MathF.Floor((rowH - lineH) / 2f);
        var axisLocal = textLocal + CapMiddle();

        // Positions dans la fenêtre : ni chiffre ni icône de suivi sur la ligne (ils sont dans l'infobulle).
        // À droite, le dessin du + s'arrête sur la marge du contenu du panneau.
        var rowLeft = Edge + 3f * S; // survol et clic dans le panneau, à 3 px de son contour
        var stepPx = ImGui.GetFontSize() * 0.6f * IconScale;
        var plusLocal = MathF.Round(width - Inner - IconInkWidth(FontAwesomeIcon.Plus, stepPx) / 2f - small / 2f);
        var stepsLocal = plusLocal - gap - small; // bouton −, puis le + juste après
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
                drawList.AddRectFilled(min, fullMax, Col(Accent with { W = 0.22f * (1f - age / 1.2f) }), 5f * S);
            else
                flashes.Remove(entry.Id);
        }
        if (hovered && !automatic)
            drawList.AddRectFilled(min, fullMax, Col(Hover), 5f * S);

        // Case ronde : anneau vide, anneau de progression, ou pastille cochée.
        var radius = RingRadius;
        var center = new Vector2(MathF.Round(origin.X + Inner + MarkColumn / 2f), MathF.Round(min.Y + axisLocal));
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
        var textX = origin.X + TextColumn;
        var textY = min.Y + textLocal;
        var maxText = origin.X + (counter && !automatic ? stepsLocal - gap : width - Inner) - textX;
        var inkLeft = InkLeft(entry.Title);
        var title = Fit(entry.Title, maxText + inkLeft);
        var textColor = entry.Done ? TextDim with { W = 0.8f } : TextMain;
        Text(drawList, new Vector2(textX - inkLeft, textY), textColor, title, outline);
        if (entry.Done)
        {
            // Trait barrant à mi-hauteur des minuscules, du début à la fin du dessin du texte.
            var strike = MathF.Max(1f, MathF.Round(S));
            var strikeY = MathF.Round(textY + LowerMiddle() - strike / 2f);
            drawList.AddRectFilled(new Vector2(textX, strikeY),
                                   new Vector2(textX - inkLeft + ImGui.CalcTextSize(title).X, strikeY + strike),
                                   Col(TextDim with { W = 0.7f }));
        }
        if (rowHovered)
            RowTooltip(entry, automatic);

        if (counter && !automatic)
        {
            // − et + contre la marge droite, visibles au survol de la ligne.
            var by = y + MathF.Round(axisLocal - small / 2f);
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

    private bool Step(string id, FontAwesomeIcon icon, float size, bool show, float px)
    {
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, new Vector2(size, size));
        if (!show && !ImGui.IsItemHovered()) return false;
        var hovered = ImGui.IsItemHovered();
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, min + new Vector2(size, size), Col(hovered ? Accent with { W = 0.30f } : new Vector4(1f, 1f, 1f, 0.08f)), 6f * S);
        DrawIcon(drawList, icon, min + new Vector2(size, size) / 2f, hovered ? TextMain : TextDim, px);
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

        // Tout objectif accompli affiche la même coche « Fait », servants tous en mission compris.
        var retainers = automatic && entry.Id == Agenda.RetainersId;
        if (entry.Done)
            Tip.Line(FontAwesomeIcon.CheckCircle, Tip.Good, "Fait");
        else if (!retainers && entry.Goal > 1)
            Tip.Line(FontAwesomeIcon.Tasks, Accent, $"{entry.Count}/{entry.Goal}", $"encore {entry.Goal - entry.Count}");
        else if (!retainers)
            Tip.Line(FontAwesomeIcon.Circle, Tip.Dim, "À faire");
        if (retainers)
            RetainerLines(agenda, now, entry.Done);

        if (entry.Id == Agenda.TreasureId && agenda.TreasureReady is { } ready && ready > now)
            Tip.Line(FontAwesomeIcon.Clock, Tip.Dim, $"Nouvelle carte dans {Remaining(ready - now)}",
                     $"le {ready.ToLocalTime():dd/MM} à {ready.ToLocalTime():HH:mm}");
        else if (entry.Id == Agenda.TreasureId)
            Tip.Line(FontAwesomeIcon.Map, Accent, "Une carte peut être récoltée", color: Tip.Dim);

        if (entry.Cycle != Cycle.Once)
        {
            var next = Clock.Next(entry.Cycle, now);
            Tip.Line(FontAwesomeIcon.Clock, Tip.Dim, $"Renouvellement dans {Remaining(next - now)}",
                     $"le {next.ToLocalTime():dd/MM} à {next.ToLocalTime():HH:mm}");
        }

        if (automatic)
            Tip.Line(FontAwesomeIcon.Magic, Accent, "Suivi automatique en jeu", color: Tip.Dim);
        else
        {
            Tip.Hint(entry.Done ? "Clic : remettre à zéro" : entry.Goal > 1 ? "Clic : ajouter une unité" : "Clic : valider");
            Tip.Hint("Clic droit : options");
        }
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
            Tip.Line(FontAwesomeIcon.Tasks, ready > 0 ? Tip.Accent : Tip.Dim, $"{ready}/{agenda.Retainers.Count}",
                 ready == 0 ? "aucune mission terminée" : ready == 1 ? "mission terminée" : "missions terminées");
        foreach (var r in agenda.Retainers)
        {
            switch (r.StatusAt(now))
            {
                case RetainerStatus.Ready:
                    Tip.Line(FontAwesomeIcon.CheckCircle, Tip.Good, r.Name, "mission terminée");
                    break;
                case RetainerStatus.Idle:
                    Tip.Line(FontAwesomeIcon.PauseCircle, Tip.Warn, r.Name, "sans mission");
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
