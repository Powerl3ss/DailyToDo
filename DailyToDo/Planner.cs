using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace DailyToDo;

internal sealed class Planner : Window
{
    private static readonly string[] Labels = { "Chaque jour", "Grande compagnie", "Chaque semaine", "Sans reset" };
    private static readonly Vector4 Gold = new(1f, .81f, .48f, 1);
    private static readonly Vector4 Mint = new(.43f, .88f, .75f, 1);
    private readonly Plugin plugin;
    private string title = "";
    private int goal = 1, cycle;
    private string? deleting;
    private bool invalid;
    internal bool Edit;

    public Planner(Plugin plugin) : base("DailyToDo###Powerl3ssDailyToDo")
    {
        this.plugin = plugin;
        Size = new Vector2(510, 550);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new(420, 350), MaximumSize = new(1600, 1800) };
    }

    internal void Clear()
    {
        title = "";
        goal = 1;
        cycle = 0;
        deleting = null;
        invalid = false;
    }

    public override void Draw()
    {
        var a = plugin.Current;
        if (a == null)
        {
            ImGui.TextDisabled("Connecte un personnage pour afficher ses objectifs.");
            return;
        }
        var now = DateTimeOffset.UtcNow;
        if (a.Refresh(now)) plugin.Save();
        var total = a.Items.Count(x => !x.Hidden);
        var done = a.Items.Count(x => !x.Hidden && x.Done);
        ImGui.TextColored(Gold, "MON CARNET");
        ImGui.SameLine();
        ImGui.TextUnformatted($"{done} / {total} objectifs");
        ImGui.SameLine();
        if (ImGui.Button(Edit ? "Retour au carnet" : "+ Ajouter / gérer")) { Edit = !Edit; Clear(); }
        ImGui.PushStyleColor(ImGuiCol.PlotHistogram, Mint);
        ImGui.ProgressBar(total == 0 ? 0 : (float)done / total, new Vector2(-1, 5), "");
        ImGui.PopStyleColor();
        ImGui.Spacing();

        if (Edit) Editor(a, now);
        else
        {
            var hide = a.HideDone;
            if (ImGui.Checkbox("Masquer les tâches terminées", ref hide)) { a.HideDone = hide; plugin.Save(); }
            if (total == 0) ImGui.TextDisabled("Ajoute une tâche ou active une activité dans Gérer.");
            else if (done == total) ImGui.TextColored(Mint, "Tout est fait. Bonne aventure !");
        }

        if (ImGui.BeginChild("liste", Vector2.Zero))
        {
            foreach (var c in Enum.GetValues<Cycle>())
            {
                var rows = a.Items.Where(x => x.Cycle == c && (Edit || (!x.Hidden && (!a.HideDone || !x.Done)))).ToArray();
                if (rows.Length == 0) continue;
                ImGui.Spacing();
                ImGui.TextColored(Gold, Labels[(int)c]);
                if (c != Cycle.Once)
                {
                    var next = Clock.Next(c, now);
                    var left = next - now;
                    ImGui.SameLine();
                    ImGui.TextDisabled($"  dans {(int)left.TotalHours} h {left.Minutes:00} min");
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Heure locale : {next.ToLocalTime():dd/MM HH:mm}");
                }
                ImGui.Separator();
                foreach (var x in rows)
                {
                    ImGui.PushID(x.Id);
                    if (Edit) Manage(a, x); else Row(x);
                    ImGui.PopID();
                }
            }
        }
        ImGui.EndChild();
    }

    private void Row(Entry x)
    {
        var done = x.Done;
        if (ImGui.Checkbox("##fait", ref done)) { x.Set(done ? x.Goal : 0); plugin.Save(); }
        ImGui.SameLine();
        if (x.Goal > 1)
        {
            if (ImGui.SmallButton("-") && x.Set(x.Count - 1)) plugin.Save();
            ImGui.SameLine();
            ImGui.TextUnformatted($"{x.Count}/{x.Goal}");
            ImGui.SameLine();
            if (ImGui.SmallButton("+") && x.Set(x.Count + 1)) plugin.Save();
            ImGui.SameLine();
        }
        ImGui.PushTextWrapPos(0);
        if (x.Done) ImGui.PushStyleColor(ImGuiCol.Text, Mint);
        ImGui.TextUnformatted(x.Title);
        if (x.Done) ImGui.PopStyleColor();
        ImGui.PopTextWrapPos();
    }

    private void Editor(Agenda a, DateTimeOffset now)
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##titre", "Nouvel objectif…", ref title, 256);
        ImGui.SetNextItemWidth(165);
        ImGui.Combo("##rythme", ref cycle, Labels, Labels.Length);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90);
        ImGui.InputInt("Qté", ref goal);
        ImGui.SameLine();
        if (ImGui.Button("Ajouter"))
        {
            invalid = !a.Add(title, goal, (Cycle)cycle, now);
            if (!invalid) { plugin.Save(); Clear(); Edit = false; }
        }
        if (invalid) ImGui.TextWrapped("Nom unique de 1 à 80 caractères et quantité de 1 à 999.");
        var auto = a.Auto;
        if (ImGui.Checkbox("Détection en jeu", ref auto)) { a.Auto = auto; plugin.Save(); }
        ImGui.SameLine();
        var login = plugin.Config.OpenOnLogin;
        if (ImGui.Checkbox("Ouvrir à la connexion", ref login)) { plugin.Config.OpenOnLogin = login; plugin.Save(); }
        ImGui.TextDisabled("Coche les activités à afficher dans ton carnet.");
    }

    private void Manage(Agenda a, Entry x)
    {
        var visible = !x.Hidden;
        if (ImGui.Checkbox("##visible", ref visible)) { x.Hidden = !visible; plugin.Save(); }
        ImGui.SameLine();
        if (!x.BuiltIn)
        {
            if (deleting == x.Id)
            {
                if (ImGui.SmallButton("Confirmer")) { a.Items.Remove(x); deleting = null; plugin.Save(); }
                ImGui.SameLine();
                if (ImGui.SmallButton("Annuler")) deleting = null;
            }
            else if (ImGui.SmallButton("Supprimer")) deleting = x.Id;
            ImGui.SameLine();
        }
        ImGui.PushTextWrapPos(0);
        ImGui.TextUnformatted(x.Title);
        ImGui.PopTextWrapPos();
    }
}
