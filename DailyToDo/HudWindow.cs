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

    /// <summary>
    /// Léger fond sombre derrière les boutons de l'en-tête, comme dans BetterChat : il s'estompe quand le fond du HUD
    /// devient opaque et disparaît sans contour du texte.
    /// </summary>
    private float HeaderBackdrop =>
        Cfg.TextOutline ? 0.55f * Math.Clamp(Cfg.OutlineStrength, 0f, 1f) * (1f - Math.Clamp(Cfg.HudOpacity, 0f, 1f)) : 0f;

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

    private static float Pad => 12f * S;

    /// <summary>Rayon des anneaux des lignes.</summary>
    private static float RingRadius => MathF.Round(ImGui.GetTextLineHeight() * 0.40f);

    /// <summary>
    /// Colonne de gauche commune à l'icône du titre et aux anneaux : assez large pour le plus grand des deux,
    /// chacun centré dedans. Elle part de la marge gauche, comme les titres de catégorie.
    /// </summary>
    private static float MarkColumn => MathF.Max(IconInkWidth(FontAwesomeIcon.ClipboardCheck), RingRadius * 2f + 2f * S);

    /// <summary>Début du dessin du titre et des noms d'objectifs, depuis le bord gauche du HUD.</summary>
    private static float TextColumn => Pad + MarkColumn + 9f * S;

    private float DrawHeader(Agenda agenda)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var width = ImGui.GetWindowSize().X;
        var lineH = ImGui.GetTextLineHeight();
        var headerH = MathF.Round(lineH + 14f * S); // même hauteur que la barre d'onglets de BetterChat

        // Axe de l'en-tête : le centre visuel du titre. Icônes et boutons se centrent dessus, pas sur le milieu de la case.
        var textLocal = MathF.Floor((headerH - lineH) / 2f);
        var axis = textLocal + CapMiddle();

        // Boutons à droite, de droite à gauche : réglages, masquer, verrou, repli. Mêmes dimensions que BetterChat :
        // la hauteur d'une ligne plus 8 px, icônes à leur taille native. Le dessin de la roue s'arrête sur la marge
        // droite, comme les éléments des lignes en dessous.
        var button = MathF.Round(lineH + 8f * S);
        var buttonY = MathF.Round(axis - button / 2f);
        var x = MathF.Round(width - Pad - IconInkWidth(FontAwesomeIcon.Cog) / 2f - button / 2f);
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##reglages", FontAwesomeIcon.Cog, button, Accent, tip: "Réglages", backdrop: HeaderBackdrop, brightIdle: Cfg.TextOutline))
            plugin.ToggleSettings();
        x -= button + 2f * S;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##masquer", FontAwesomeIcon.EyeSlash, button, Accent, tip: "Masquer le HUD\n/dailytodo pour le réafficher", backdrop: HeaderBackdrop, brightIdle: Cfg.TextOutline))
            plugin.ToggleHud();
        x -= button + 2f * S;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##verrou", FontAwesomeIcon.Thumbtack, button, Accent, Cfg.HudLocked,
                       Cfg.HudLocked ? "Déverrouiller la position" : "Verrouiller la position", backdrop: HeaderBackdrop, brightIdle: Cfg.TextOutline))
        {
            Cfg.HudLocked = !Cfg.HudLocked;
            plugin.Save();
        }
        x -= button + 2f * S;
        ImGui.SetCursorPos(new Vector2(x, buttonY));
        if (IconButton("##repli", Cfg.HudCollapsed ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronUp, button, Accent,
                       tip: Cfg.HudCollapsed ? "Déplier" : "Replier", backdrop: HeaderBackdrop, brightIdle: Cfg.TextOutline))
        {
            Cfg.HudCollapsed = !Cfg.HudCollapsed;
            plugin.Save();
        }

        // Titre, coupé avant les boutons. L'icône occupe la même colonne que les anneaux des lignes, et le titre
        // commence là où commencent les noms des objectifs. L'espace libre de l'en-tête sert à déplacer le HUD.
        var textY = origin.Y + textLocal;
        drawList.PushClipRect(origin, origin + new Vector2(x - 4f * S, headerH), true);
        DrawIcon(drawList, FontAwesomeIcon.ClipboardCheck, new Vector2(origin.X + Pad + MarkColumn / 2f, origin.Y + axis), Accent);
        Text(drawList, new Vector2(origin.X + TextColumn - InkLeft("Objectifs"), textY), TextMain, "Objectifs", Outline);
        drawList.PopClipRect();

        // Trait sur toute la largeur entre l'en-tête et la liste, comme sous les onglets de BetterChat.
        // Même teinte que le contour du HUD pour rester visible sans fond.
        if (!Cfg.HudCollapsed)
            drawList.AddRectFilled(origin + new Vector2(0f, headerH - 1f), origin + new Vector2(width, headerH),
                                   Col(new Vector4(1f, 1f, 1f, 0.12f)));

        return headerH + (Cfg.HudCollapsed ? 0f : 4f * S);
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

        // Sans catégories, un léger espace sépare la liste de l'en-tête.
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
                var labelText = Labels[(int)cycle].ToUpperInvariant();
                var labelPos = ImGui.GetCursorScreenPos() + new Vector2(Pad, 0f);
                Text(drawList, labelPos - new Vector2(InkLeft(labelText), 0f), Accent with { W = 0.85f }, labelText, outline);
                // L'échéance n'est plus écrite : elle s'affiche au survol du titre de la catégorie.
                if (cycle != Cycle.Once && ImGui.IsWindowHovered() &&
                    ImGui.IsMouseHoveringRect(labelPos - new Vector2(Pad, 0f), labelPos + new Vector2(width - Pad, lineH), true))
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
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Pad - InkLeft(more), 0f), TextDim, more, outline);
            y += lineH + 4f * S;
        }

        var visible = agenda.Items.Where(x => !x.Hidden).ToList();
        if (visible.Count == 0 || !any)
        {
            y += 6f * S;
            ImGui.SetCursorPos(new Vector2(0f, y));
            var message = visible.Count > 0 ? "Tout est fait. Bonne aventure !" : "Aucun objectif affiché.";
            var pos = ImGui.GetCursorScreenPos() + new Vector2(Pad - InkLeft(message), 0f);
            Text(drawList, pos, visible.Count > 0 ? Success : TextDim, message, outline);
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
            const string allDone = "Tout est fait. Bonne aventure !";
            Text(drawList, ImGui.GetCursorScreenPos() + new Vector2(Pad - InkLeft(allDone), 0f), Success, allDone, outline);
            y += lineH;
        }

        return y + 10f * S;
    }

    private void DrawRow(Entry entry, bool automatic, float y, float width, float rowH, double time, float outline)
    {
        var drawList = ImGui.GetWindowDrawList();
        var lineH = ImGui.GetTextLineHeight();
        var counter = entry.Goal > 1;
        var small = MathF.Round(lineH + 2f * S);
        var gap = 4f * S;

        // Axe de la ligne : le centre visuel du nom. Anneau, baguette et boutons − et + se centrent dessus.
        var textLocal = MathF.Floor((rowH - lineH) / 2f);
        var axisLocal = textLocal + CapMiddle();

        // Positions dans la fenêtre : aucun chiffre sur la ligne (ils sont dans l'infobulle). À droite, le dessin
        // de la baguette et celui du + s'arrêtent sur la marge, comme la roue de l'en-tête.
        var rowLeft = 4f * S;
        var badgePx = ImGui.GetFontSize() * 0.6f;
        var plusLocal = MathF.Round(width - Pad - IconInkWidth(FontAwesomeIcon.Plus, badgePx) / 2f - small / 2f);
        var stepsLocal = plusLocal - gap - small; // bouton −, puis le + juste après
        var badgeCenter = width - Pad - IconInkWidth(FontAwesomeIcon.Magic, badgePx) / 2f;
        var badgeLocal = badgeCenter - small / 2f; // début de la place prise par la baguette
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
        var radius = RingRadius;
        var center = new Vector2(MathF.Round(origin.X + Pad + MarkColumn / 2f), MathF.Round(min.Y + axisLocal));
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
        var maxText = origin.X + (automatic ? badgeLocal - gap : counter ? stepsLocal - gap : width - Pad) - textX;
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

        // Les objectifs automatiques portent une petite baguette à la place des boutons − et +.
        if (automatic)
            DrawIcon(drawList, FontAwesomeIcon.Magic, origin + new Vector2(badgeCenter, axisLocal), Accent with { W = 0.75f }, badgePx);

        if (counter && !automatic)
        {
            // − et + contre la marge droite, visibles au survol de la ligne.
            var by = y + MathF.Round(axisLocal - small / 2f);
            ImGui.SetCursorPos(new Vector2(stepsLocal, by));
            if (Step("##moins", FontAwesomeIcon.Minus, small, hovered) && entry.Set(entry.Count - 1)) plugin.Save();
            ImGui.SetCursorPos(new Vector2(plusLocal, by));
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
        DrawIcon(drawList, icon, min + new Vector2(size, size) / 2f, hovered ? TextMain : TextDim, ImGui.GetFontSize() * 0.6f);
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
