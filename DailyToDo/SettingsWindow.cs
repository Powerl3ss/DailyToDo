using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using static DailyToDo.Ui;

namespace DailyToDo;

/// <summary>Roue flottante et éditeur de la rubrique sélectionnée.</summary>
internal sealed class SettingsWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private Configuration Cfg => plugin.Config;
    private Vector4 Accent => Cfg.AccentColor with { W = 1f };

    private string title = "";
    private int goal = 1, cycle;
    private string? deleting;
    private bool invalid;
    private readonly Powerl3ss.Settings.SettingsDial dial = new(Plugin.Pi.UiBuilder.FontAtlas,
        (FontAwesomeIcon.Tasks, "Objectifs"), (FontAwesomeIcon.Desktop, "Position"),
        (FontAwesomeIcon.Eye, "Visibilité"), (FontAwesomeIcon.Palette, "Apparence"));
    private int section;
    internal bool ShowGoals { get => section == 0; set { section = value ? 0 : 1; dial.Open(section); } }

    private IDisposable? windowStyle;
    private IDisposable? windowColors;

    public SettingsWindow(Plugin plugin) : base("DailyToDo | Réglages###Powerl3ssDailyToDoSettings")
    {
        this.plugin = plugin;
        SizeCondition = ImGuiCond.Always;
    }

    // Filet de sécurité : une modification dont la fin n'a pas été vue (sélecteur de couleur) est écrite à la fermeture.
    public override void OnClose() { dial.Reset(); plugin.Save(); }

    public void Dispose() => dial.Dispose();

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
        Size = new Vector2(Powerl3ss.Settings.SettingsDial.Diameter(S));
        Flags = dial.Prepare(S);
        windowStyle = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 12f * S)
                            .Push(ImGuiStyleVar.WindowPadding, Vector2.Zero)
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
        if (!dial.Draw("DailyToDo", section, S, Accent, i => section = i, DrawSection))
            IsOpen = false;
    }

    private void DrawSection()
    {
        ImGui.SetCursorPos(new Vector2(14f, 6f) * S);
        using var content = ImRaii.Child($"##section{section}", new Vector2(-14f * S, -6f * S), false);
        if (!content.Success) return;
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
               "Les objectifs du jeu (missions aléatoires, sociétés alliées, chasse, Mini Cactpot, livraisons, carnet de Khloe, Doma, servants, carte au trésor) se cochent seuls et ne se cochent plus à la main. Désactivée, ils redeviennent manuels.",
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
        if (text != x.Title && ImGui.IsItemHovered()) Tip.Show(x.Title);

        ImGui.SameLine(startX + full - controlsW);
        if (deleting == x.Id)
        {
            if (Button("##confirmer", "Supprimer", Accent, danger: true)) { a.Items.Remove(x); deleting = null; plugin.Save(); }
            ImGui.SameLine();
            if (Button("##annuler", "Annuler", Accent)) deleting = null;
            return;
        }

        using (ImRaii.Disabled(first))
            if (IconButton("##monter", FontAwesomeIcon.ChevronUp, button, Accent, tip: first ? null : "Monter", shift: Bias) && a.Move(x, -1)) plugin.Save();
        ImGui.SameLine(0f, 4f * S);
        using (ImRaii.Disabled(last))
            if (IconButton("##descendre", FontAwesomeIcon.ChevronDown, button, Accent, tip: last ? null : "Descendre", shift: Bias) && a.Move(x, 1)) plugin.Save();
        ImGui.SameLine(0f, 8f * S);

        if (a.IsAutomatic(x))
            FixedGoal(x, goalW);
        else
        {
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
            if (ImGui.IsItemHovered()) Tip.Show("Quantité à atteindre");
        }

        if (!x.BuiltIn)
        {
            ImGui.SameLine(0f, 4f * S);
            if (IconButton("##supprimer", FontAwesomeIcon.TrashAlt, button, Danger, tip: "Supprimer l'objectif", shift: Bias)) deleting = x.Id;
        }
    }

    /// <summary>Quantité en lecture seule : la détection en jeu la fixe, la modifier fausserait le suivi.</summary>
    private void FixedGoal(Entry x, float width)
    {
        var height = ImGui.GetFrameHeight();
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(width, height);
        ImGui.InvisibleButton("##quantiteFixe", new Vector2(width, height));
        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(min, max, Col(InputBg with { W = 0.45f }), ImGui.GetStyle().FrameRounding);
        var padding = ImGui.GetStyle().FramePadding;
        var label = x.Id == Agenda.RetainersId ? "selon servants" : x.Goal.ToString();
        // Texte placé comme dans les champs voisins (marge du cadre), cadenas centré sur le centre visuel de ce texte
        // et dessin du cadenas arrêté sur la marge droite du cadre.
        var textTop = min.Y + padding.Y;
        var lockPx = ImGui.GetFontSize() * 0.6f;
        var lockW = IconInkWidth(FontAwesomeIcon.Lock, lockPx);
        drawList.AddText(new Vector2(MathF.Round(min.X + padding.X), MathF.Round(textTop)),
                         Col(TextDim), Fit(label, width - padding.X * 3f - lockW));
        DrawIcon(drawList, FontAwesomeIcon.Lock, new Vector2(max.X - padding.X - lockW / 2f, textTop + CapMiddle()),
                 TextDim with { W = 0.7f }, lockPx);
        if (ImGui.IsItemHovered())
            Tip.Show(x.Id == Agenda.RetainersId
                ? "Quantité verrouillée\nFixée par la détection en jeu : le nombre de servants."
                : "Quantité verrouillée\nFixée par la détection en jeu.\nDésactiver la détection pour la modifier.");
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
        Toggle("Afficher l'état dans l'en-tête", "La pastille « En cours » ou « Terminé » à côté du titre du HUD.",
               Cfg.ShowStatus, v => Cfg.ShowStatus = v);
        Toggle("Afficher les catégories", "Les séparateurs « Chaque jour », « Chaque semaine »… entre les objectifs. Masqués, la liste est continue.",
               Cfg.ShowCategories, v => Cfg.ShowCategories = v);
        Toggle("Masquer en combat", null, Cfg.HideInCombat, v => Cfg.HideInCombat = v);
        Toggle("Masquer en instance", "Donjons, raids, défis et autres contenus instanciés.", Cfg.HideInDuty, v => Cfg.HideInDuty = v);

    }

    private void Appearance()
    {
        Section("Apparence");
        Slider("Opacité du fond", "0 = fond complètement retiré.", Cfg.HudOpacity, 0f, 1f, "%.2f", v => Cfg.HudOpacity = v);
        Slider("Taille du texte", null, Cfg.FontSize, 12f, 26f, "%.0f px", v => Cfg.FontSize = MathF.Round(v));
        Slider("Taille des icônes", "Icônes de l'en-tête et boutons − et + du HUD.", Cfg.IconScale, 60f, 160f, "%.0f %%",
               v => Cfg.IconScale = MathF.Round(v / 5f) * 5f);
        Toggle("Contour du HUD", "Un fin liseré clair autour du HUD, comme pour le chat de BetterChat.", Cfg.HudBorder, v => Cfg.HudBorder = v);
        Toggle("Contour sombre autour du texte", "Garde le texte lisible sur le décor quand le fond est transparent.",
               Cfg.TextOutline, v => Cfg.TextOutline = v);
        using (ImRaii.Disabled(!Cfg.TextOutline))
            Slider("Intensité du contour", null, Cfg.OutlineStrength, 0.1f, 1f, "%.2f", v => Cfg.OutlineStrength = v);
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
            Cfg.IconScale = d.IconScale;
            Cfg.TextOutline = d.TextOutline;
            Cfg.OutlineStrength = d.OutlineStrength;
            Cfg.HudBorder = d.HudBorder;
            Cfg.AccentColor = d.AccentColor;
            Cfg.ShowCategories = d.ShowCategories;
            Cfg.ShowStatus = d.ShowStatus;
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
