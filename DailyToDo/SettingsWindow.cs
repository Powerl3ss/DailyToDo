using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace DailyToDo;

/// <summary>Les réglages de DailyToDo : les objectifs, le HUD et son apparence.</summary>
internal sealed class SettingsWindow(Plugin plugin) : HudSettings("DailyToDo", plugin)
{
    private readonly Plugin plugin = plugin;

    protected override IReadOnlyList<string> Tabs { get; } = new[] { "Objectifs", "HUD", "Apparence" };

    /// <summary>Un autre personnage : rien à garder d'une saisie en cours.</summary>
    internal void Clear() => Say("");

    protected override void DrawTab(int index)
    {
        switch (index)
        {
            case 0: Goals(); break;
            case 1: Hud(); break;
            default: LookRows(); break;
        }
    }

    private void Goals()
    {
        if (plugin.Current is not { } a)
        {
            Group("Détection");
            Note("Les objectifs apparaissent une fois un personnage connecté.");
            return;
        }
        var now = DateTimeOffset.UtcNow;
        Group("Détection");
        Toggle("Détection en jeu",
               "Les objectifs du jeu se cochent seuls. Désactivée, ils se cochent à la main et leur quantité se modifie.",
               a.Auto, true, v => a.Auto = v);

        (Entry Item, int Way)? move = null;
        foreach (var cycle in Enum.GetValues<Cycle>())
        {
            var rows = a.Items.Where(x => x.Cycle == cycle).ToArray();
            Group(HudWindow.Labels[(int)cycle], cycle == Cycle.Once ? "" : $"dans {HudWindow.Remaining(Clock.Next(cycle, now) - now)}");
            for (var i = 0; i < rows.Length; i++)
            {
                ImGui.PushID(rows[i].Id);
                if (Goal(a, rows[i], i == 0, i == rows.Length - 1) is var way and not 0) move = (rows[i], way);
                ImGui.PopID();
            }

            if (Entry($"objectif{(int)cycle}", "Ajouter un objectif", "Nom de l'objectif, puis Entrée", 80) is not { } title) continue;
            if (a.Add(title, 1, cycle, now)) Touch();
            else Say("Ce nom est déjà pris par un autre objectif.", true);
        }

        // Après la boucle : l'ordre change dans la liste qu'elle parcourt.
        if (move is { } m && a.Move(m.Item, m.Way)) Touch();
    }

    private int Goal(Agenda a, Entry x, bool first, bool last)
    {
        var automatic = a.IsAutomatic(x);
        var help = automatic
            ? "Détecté en jeu : il se coche seul et sa quantité est fixée. Le carré l'affiche ou le masque dans le HUD."
            : "Le carré affiche ou masque l'objectif dans le HUD. La poignée change l'ordre, et la quantité se tape aussi au clavier.";
        if (!Begin(x.Title, help, color: x.Hidden ? Tip.Graphite : Tip.Mist)) return 0;

        var way = Grip("##poignee", 0, first, last);
        if (Check("##visible", 1, !x.Hidden, x.Hidden ? "Afficher dans le HUD" : "Masquer dans le HUD"))
        {
            x.Hidden = !x.Hidden;
            Touch();
        }

        if (!x.BuiltIn && Cell("##supprimer", FontAwesomeIcon.Times, "Supprimer", danger: true))
            Confirm($"Supprimer « {x.Title} »", FontAwesomeIcon.TrashAlt, () => a.Items.Remove(x));
        if (automatic)
            Trail(x.Id == Agenda.RetainersId ? "selon servants" : x.Goal.ToString());
        else
        {
            if (x.BuiltIn) ToEdge();
            Number(x.Goal, 1, 999, g =>
            {
                x.Goal = g;
                x.Observed = Math.Min(x.Observed, g);
                x.Set(Math.Min(x.Count, g));
            });
        }
        End();
        return way;
    }

    private void Hud()
    {
        HudWindowRows("/dailytodo");
        Group("Contenu");
        Toggle("Catégories", "Les bandes « chaque jour », « chaque semaine »… entre les objectifs. Masquées, la liste est continue.",
               Cfg.ShowCategories, D.ShowCategories, v => Cfg.ShowCategories = v);
        if (plugin.Current is { } a)
            Toggle("Masquer les objectifs terminés", "Propre à chaque personnage.", a.HideDone, false, v => a.HideDone = v);
        Group("Visibilité");
        Several("Masquer quand", "Plusieurs choix possibles. L'affichage revient tout seul ensuite.",
                ("En combat", Cfg.HideInCombat, D.HideInCombat, v => Cfg.HideInCombat = v),
                ("En instance", Cfg.HideInDuty, D.HideInDuty, v => Cfg.HideInDuty = v));
    }
}
