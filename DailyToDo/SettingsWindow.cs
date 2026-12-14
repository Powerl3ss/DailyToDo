using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static DailyToDo.Ui;

namespace DailyToDo;

/// <summary>Réglages : la liste des objectifs d'un côté, l'apparence du HUD de l'autre.</summary>
internal sealed class SettingsWindow : Window
{
    private readonly Plugin plugin;
    private Configuration Cfg => plugin.Config;
    private Vector4 Accent => Cfg.AccentColor with { W = 1f };

    private string title = "";
    private int goal = 1, cycle;
    private string? deleting;
    private bool invalid;
    private readonly Powerl3ss.Settings.SettingsDial dial = new(
        (FontAwesomeIcon.Tasks, "Objectifs"), (FontAwesomeIcon.Desktop, "Position"),
        (FontAwesomeIcon.Eye, "Visibilité"), (FontAwesomeIcon.Palette, "Apparence"));
    private int section;
    internal bool ShowGoals { get => section == 0; set => section = value ? 0 : 1; }

    private IDisposable? windowStyle;
    private IDisposable? windowColors;

    public SettingsWindow(Plugin plugin) : base("DailyToDo | Réglages###Powerl3ssDailyToDoSettings")
    {
        this.plugin = plugin;
        Size = new Vector2(960, 660);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(460, 380), MaximumSize = new(1400, 1800) };
    }

    // Filet de sécurité : une modification dont la fin n'a pas été vue (sélecteur de couleur) est écrite à la fermeture.
    public override void OnClose() => plugin.Save();

    internal void Clear()
    {
        title = "";
        goal = 1;
        cycle = 0;
        deleting = null;
        invalid = false;
    }

    public override void PreDraw()
    {
        windowStyle = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 12f * S)
                            .Push(ImGuiStyleVar.WindowPadding, new Vector2(16f, 14f) * S)
                            .Push(ImGuiStyleVar.FrameRounding, 7f * S)
                            .Push(ImGuiStyleVar.GrabRounding, 7f * S)
                            .Push(ImGuiStyleVar.PopupRounding, 8f * S)
                            .Push(ImGuiStyleVar.FramePadding, new Vector2(9f, 5f) * S)
                            .Push(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 8f) * S)
                            .Push(ImGuiStyleVar.ScrollbarSize, 8f * S);
        windowColors = ImRaii.PushColor(ImGuiCol.WindowBg, WindowBg with { W = 0.97f })
                             .Push(ImGuiCol.TitleBg, WindowBg)
                             .Push(ImGuiCol.TitleBgActive, PanelBg)
                             .Push(ImGuiCol.TitleBgCollapsed, WindowBg)
                             .Push(ImGuiCol.Border, Line)
                             .Push(ImGuiCol.Separator, Line)
                             .Push(ImGuiCol.ChildBg, Vector4.Zero)
                             .Push(ImGuiCol.PopupBg, PopupBg)
                             .Push(ImGuiCol.Text, TextMain)
                             .Push(ImGuiCol.TextDisabled, TextDim)
                             .Push(ImGuiCol.FrameBg, InputBg)
                             .Push(ImGuiCol.FrameBgHovered, InputBgHover)
                             .Push(ImGuiCol.FrameBgActive, Accent with { W = 0.30f })
                             .Push(ImGuiCol.Button, InputBg)
                             .Push(ImGuiCol.ButtonHovered, InputBgHover)
                             .Push(ImGuiCol.ButtonActive, Accent with { W = 0.35f })
                             .Push(ImGuiCol.Header, Accent with { W = 0.20f })
                             .Push(ImGuiCol.HeaderHovered, Accent with { W = 0.30f })
                             .Push(ImGuiCol.HeaderActive, Accent with { W = 0.40f })
                             .Push(ImGuiCol.CheckMark, Accent)
                             .Push(ImGuiCol.SliderGrab, Accent)
                             .Push(ImGuiCol.SliderGrabActive, Vector4.Lerp(Accent, Vector4.One, 0.2f))
                             .Push(ImGuiCol.ScrollbarBg, Vector4.Zero)
                             .Push(ImGuiCol.ScrollbarGrab, new Vector4(1f, 1f, 1f, 0.14f))
                             .Push(ImGuiCol.ScrollbarGrabHovered, new Vector4(1f, 1f, 1f, 0.24f))
                             .Push(ImGuiCol.ScrollbarGrabActive, Accent with { W = 0.6f });
    }

    public override void PostDraw()
    {
        windowColors?.Dispose();
        windowColors = null;
        windowStyle?.Dispose();
        windowStyle = null;
    }

    public override void Draw()
    {
        var start = ImGui.GetCursorScreenPos();
        var area = ImGui.GetContentRegionAvail();
        bool beside = area.X >= 720f * S;
        bool strip = !beside && area.Y < 525f * S;
        var panel = beside ? new Vector2(Math.Min(398f * S, area.X - 492f * S), area.Y)
            : new Vector2(area.X, (strip ? 39f : 226f) * S);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(start, start + panel, Col(PanelBg), 16f * S);
        dl.AddRect(start, start + panel, Col(Line), 16f * S);
        var inset = strip ? Vector2.Zero : new Vector2(12f * S);
        section = dial.Draw(start + inset, start + panel - inset, section, S, Accent, strip);
        var offset = beside ? new Vector2(panel.X + 16f * S, 0) : new Vector2(0, panel.Y + 10f * S);
        ImGui.SetCursorScreenPos(start + offset);
        using var page = ImRaii.Child($"##settings{section}", area - offset, false);
        if (!page.Success) return;
        var reveal = dial.Reveal;
        using var fade = ImRaii.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * (.18f + .82f * reveal));
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (1f - reveal) * 12f * S);
        switch (section)
        {
            case 0: Goals(); break;
            case 1: Display(); break;
            case 2: Visibility(); break;
            case 3: Appearance(); break;
        }
    }

    // ------------------------------------------------------------ Objectifs

    private void Goals()
    {
        var a = plugin.Current;
        if (a == null)
        {
            ImGui.TextDisabled("Les objectifs apparaissent une fois un personnage connecté.");
            return;
        }
        var now = DateTimeOffset.UtcNow;

        Section("Nouvel objectif");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##titre", "Nom de l'objectif…", ref title, 256, ImGuiInputTextFlags.EnterReturnsTrue))
            Add(a, now);
        ImGui.SetNextItemWidth(170f * S);
        ImGui.Combo("##rythme", ref cycle, HudWindow.Labels, HudWindow.Labels.Length);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110f * S);
        ImGui.InputInt("Quantité", ref goal);
        if (ImGui.GetContentRegionAvail().X > 455f * S) ImGui.SameLine();
        if (Button("##ajouter", "Ajouter", Accent, primary: true)) Add(a, now);
        if (invalid) ImGui.TextColored(Danger, "Nom unique de 1 à 80 caractères et quantité de 1 à 999.");

        Toggle("Détection en jeu",
               "Mini Cactpot, livraisons de grande compagnie et commandes spéciales se cochent seuls et ne se cochent plus à la main. Désactivée, ils redeviennent manuels. Expérimental.",
               a.Auto, v => a.Auto = v);

        foreach (var c in Enum.GetValues<Cycle>())
        {
            var rows = a.Items.Where(x => x.Cycle == c).ToArray();
            if (rows.Length == 0) continue;
            var label = HudWindow.Labels[(int)c];
            Section(c == Cycle.Once ? label : $"{label} · dans {HudWindow.Remaining(Clock.Next(c, now) - now)}");
            for (var i = 0; i < rows.Length; i++)
            {
                ImGui.PushID(rows[i].Id);
                Manage(a, rows[i], i == 0, i == rows.Length - 1);
                ImGui.PopID();
            }
        }
        ImGui.Spacing();
        ImGui.TextDisabled("L'interrupteur affiche ou masque l'objectif dans le HUD. Les flèches changent l'ordre.");
    }

    private void Add(Agenda a, DateTimeOffset now)
    {
        invalid = !a.Add(title, goal, (Cycle)cycle, now);
        if (invalid) return;
        plugin.Save();
        Clear();
    }

    private void Manage(Agenda a, Entry x, bool first, bool last)
    {
        var startX = ImGui.GetCursorPosX();
        var full = ImGui.GetContentRegionAvail().X;
        var button = ImGui.GetFrameHeight();
        var goalW = 96f * S;
        var deleteW = x.BuiltIn ? 0f : deleting == x.Id ? 0f : button + 4f * S;
        var controlsW = button * 2f + 4f * S + 8f * S + goalW + deleteW;
        if (deleting == x.Id) controlsW = ImGui.CalcTextSize("Supprimer").X + ImGui.CalcTextSize("Annuler").X + 60f * S;

        var visible = !x.Hidden;
        if (Switch("##visible", ref visible, Accent))
        {
            x.Hidden = !visible;
            plugin.Save();
        }
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var room = full - (ImGui.GetCursorPosX() - startX) - controlsW - 8f * S;
        var text = Fit(x.Title, MathF.Max(20f, room));
        ImGui.TextColored(x.Hidden ? TextDim : TextMain, text);
        if (text != x.Title && ImGui.IsItemHovered()) ImGui.SetTooltip(x.Title);

        ImGui.SameLine(startX + full - controlsW);
        if (deleting == x.Id)
        {
            if (Button("##confirmer", "Supprimer", Accent, danger: true)) { a.Items.Remove(x); deleting = null; plugin.Save(); }
            ImGui.SameLine();
            if (Button("##annuler", "Annuler", Accent)) deleting = null;
            return;
        }

        using (ImRaii.Disabled(first))
            if (IconButton("##monter", FontAwesomeIcon.ChevronUp, button, Accent, tip: first ? null : "Monter") && a.Move(x, -1)) plugin.Save();
        ImGui.SameLine(0f, 4f * S);
        using (ImRaii.Disabled(last))
            if (IconButton("##descendre", FontAwesomeIcon.ChevronDown, button, Accent, tip: last ? null : "Descendre") && a.Move(x, 1)) plugin.Save();
        ImGui.SameLine(0f, 8f * S);

        ImGui.SetNextItemWidth(goalW);
        var g = x.Goal;
        if (ImGui.InputInt("##quantite", ref g))
        {
            g = Math.Clamp(g, 1, 999);
            if (g != x.Goal)
            {
                x.Goal = g;
                x.Observed = Math.Min(x.Observed, g);
                x.Set(Math.Min(x.Count, g));
                plugin.Save();
            }
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Quantité à atteindre");

        if (!x.BuiltIn)
        {
            ImGui.SameLine(0f, 4f * S);
            if (IconButton("##supprimer", FontAwesomeIcon.TrashAlt, button, Danger, tip: "Supprimer l'objectif")) deleting = x.Id;
        }
    }

    // ------------------------------------------------------------ Affichage

    private void Display()
    {
        Section("HUD");
        Toggle("Afficher le HUD", "Aussi avec /dailytodo, /ptodo ou le bouton du HUD.", Cfg.HudVisible, v => Cfg.HudVisible = v);
        Toggle("Verrouiller la position", "Le HUD ne se déplace plus et ne change plus de largeur. Aussi avec la punaise du HUD.",
               Cfg.HudLocked, v => Cfg.HudLocked = v);
        using (ImRaii.Disabled(!Cfg.HudLocked))
            Toggle("Laisser passer les clics", "Une fois verrouillé, le HUD ignore la souris. Déverrouillage ici ou avec /dailytodo lock.",
                   Cfg.HudClickThrough, v => Cfg.HudClickThrough = v);
        if (Button("##replacer", "Replacer le HUD", Accent)) plugin.ResetHudPosition();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled("S'il a disparu hors de l'écran.");

    }

    private void Visibility()
    {
        Section("Contenu");
        if (plugin.Current is { } a)
            Toggle("Masquer les tâches terminées", "Propre à chaque personnage.", a.HideDone, v => a.HideDone = v);
        Toggle("Afficher les échéances", "Le temps restant avant chaque renouvellement.", Cfg.ShowCountdowns, v => Cfg.ShowCountdowns = v);
        Toggle("Masquer en combat", null, Cfg.HideInCombat, v => Cfg.HideInCombat = v);
        Toggle("Masquer en instance", "Donjons, raids, défis et autres contenus instanciés.", Cfg.HideInDuty, v => Cfg.HideInDuty = v);

    }

    private void Appearance()
    {
        Section("Apparence");
        Slider("Opacité du fond", "0 = fond complètement retiré.", Cfg.HudOpacity, 0f, 1f, "%.2f", v => Cfg.HudOpacity = v);
        Slider("Taille du texte", null, Cfg.FontSize, 12f, 26f, "%.0f px", v => Cfg.FontSize = MathF.Round(v));
        Toggle("Contour du HUD", "Un fin liseré clair autour du HUD, comme pour le chat de BetterChat.", Cfg.HudBorder, v => Cfg.HudBorder = v);
        Toggle("Contour sombre autour du texte", "Garde le texte lisible sur le décor quand le fond est transparent.",
               Cfg.TextOutline, v => Cfg.TextOutline = v);
        var color = Cfg.AccentColor;
        if (ImGui.ColorEdit4("##accent", ref color, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.NoAlpha))
            Cfg.AccentColor = color with { W = 1f };
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.Save();
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Couleur d'accent");

        ImGui.Spacing();
        ImGui.TextWrapped("La réinitialisation inclut la visibilité et le passage des clics.");
        if (Button("##defaut", "Rétablir l'affichage par défaut", Accent))
        {
            var d = new Configuration();
            Cfg.HudOpacity = d.HudOpacity;
            Cfg.FontSize = d.FontSize;
            Cfg.TextOutline = d.TextOutline;
            Cfg.HudBorder = d.HudBorder;
            Cfg.AccentColor = d.AccentColor;
            Cfg.ShowCountdowns = d.ShowCountdowns;
            Cfg.HideInCombat = d.HideInCombat;
            Cfg.HideInDuty = d.HideInDuty;
            Cfg.HudClickThrough = d.HudClickThrough;
            plugin.Save();
        }
    }

    // ------------------------------------------------------------ Petits blocs

    private void Section(string text)
    {
        ImGui.Spacing();
        ImGui.TextColored(Accent, text.ToUpperInvariant());
        ImGui.Separator();
    }

    private void Toggle(string label, string? description, bool value, Action<bool> setter)
    {
        var v = value;
        if (Switch($"##{label}", ref v, Accent))
        {
            setter(v);
            plugin.Save();
        }
        ImGui.SameLine(0f, 10f * S);
        ImGui.BeginGroup();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (description != null)
        {
            ImGui.PushTextWrapPos(0f);
            ImGui.TextColored(TextDim, description);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndGroup();
    }

    private void Slider(string label, string? description, float value, float min, float max, string format, Action<float> setter)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (description != null)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(description);
        }
        var v = value;
        ImGui.SetNextItemWidth(-1);
        // Le HUD suit le curseur en direct ; le fichier n'est écrit qu'une fois le curseur relâché.
        if (ImGui.SliderFloat($"##{label}", ref v, min, max, format))
            setter(v);
        if (ImGui.IsItemDeactivatedAfterEdit())
            plugin.Save();
    }
}
