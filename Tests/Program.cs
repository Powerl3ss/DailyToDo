using System;
using System.Linq;
using System.Text.Json;
using DailyToDo;

var checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}

var tue = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
foreach (var (cycle, hour) in new[] { (Cycle.Daily, 15), (Cycle.Company, 20), (Cycle.Weekly, 8) })
{
    var edge = tue.AddHours(hour);
    var before = edge.AddTicks(-1);
    var next = edge.AddDays(cycle == Cycle.Weekly ? 7 : 1);
    Check(Clock.Next(cycle, before) == edge, "Avant");
    Check(Clock.Next(cycle, edge) == next, "À la seconde du reset");
    Check(Clock.Next(cycle, edge.ToOffset(TimeSpan.FromHours(11))) == next, "Fuseau");
    var item = new Entry { Cycle = cycle, Goal = 3 };
    item.Refresh(before);
    item.Observe(2);
    Check(!item.Refresh(before) && item.Count == 2, "Conserver");
    Check(item.Refresh(edge) && item.Count == 0 && item.Observed == 0, "Effacer");
    item.Set(3);
    Check(item.Refresh(edge.AddDays(40)) && item.Count == 0, "Retour hors ligne");
}
for (int i = 0; i < 7; i++)
    Check(Clock.Next(Cycle.Weekly, tue.AddDays(-i)) == tue.AddHours(8), "Mardi");
var a = Agenda.Create();
var b = Agenda.Create();
a.Refresh(tue);
a.Items[0].Set(5);
Check(a.Items[0].Count == 3 && b.Items[0].Count == 0, "Limite et personnages");
Check(a.Add(" Pêche ", 2, Cycle.Once, tue), "Ajout");
Check(!a.Add("pêche", 1, Cycle.Once, tue), "Doublon");
Check(!a.Add(" ", 1, Cycle.Once, tue), "Vide");
Check(!a.Add("test", 0, Cycle.Once, tue), "Quantité");
var last = a.Items.Last();
last.Set(2);
last.Hidden = true;
a.Refresh(tue.AddYears(1));
Check(last.Done, "Sans reset");
var restored = JsonSerializer.Deserialize<Agenda>(JsonSerializer.Serialize(a))!;
Check(restored.Items.Last().Hidden && restored.Items.Last().Done && restored.Items.Last().Title == "Pêche", "Sauvegarde");
var gc = a.Items.Single(x => x.Id == "craft");
Check(gc.Observe(4) && gc.Count == 4, "Livraisons");
gc.Set(2);
Check(!gc.Observe(4) && gc.Count == 2, "Correction");
Check(gc.Observe(5) && gc.Count == 5, "Nouvelle livraison");
Check(a.Items.Select(x => x.Id).Distinct().Count() == a.Items.Count, "Identifiants");
var auto = Agenda.Create();
Check(Agenda.Detected.All(id => auto.Items.Any(x => x.Id == id)), "Objectifs détectés présents");
Check(auto.Add("Perso", 1, Cycle.Daily, DateTimeOffset.UtcNow), "Ajout perso");
Check(auto.Items.Where(x => x.BuiltIn).All(auto.IsAutomatic) && !auto.IsAutomatic(auto.Items.Single(x => x.Title == "Perso")), "Automatique");
var synced = auto.Items.Single(x => x.Id == "society");
Check(synced.Sync(5) && synced.Count == 5 && synced.Sync(2) && synced.Count == 2 && !synced.Sync(2), "Lecture qui fait foi");
Check(synced.Sync(40) && synced.Count == synced.Goal, "Lecture bornée");
auto.Auto = false;
Check(!auto.IsAutomatic(auto.Items.Single(x => x.Id == "mini")), "Détection coupée");
var order = Agenda.Create();
var weekly = order.Items.Where(x => x.Cycle == Cycle.Weekly).Select(x => x.Id).ToArray();
var tails = order.Items.Single(x => x.Id == "tails");
Check(order.Move(tails, -1), "Monter");
Check(order.Items.Where(x => x.Cycle == Cycle.Weekly).First().Id == "tails", "Ordre du rythme");
Check(order.Items.IndexOf(order.Items.Single(x => x.Id == "mini")) == 0, "Autres rythmes intacts");
Check(!order.Move(tails, -1), "Déjà en tête");
Check(order.Move(tails, 1) && order.Items.Where(x => x.Cycle == Cycle.Weekly).Select(x => x.Id).SequenceEqual(weekly), "Redescendre");
Console.WriteLine($"{checks} contrôles réussis.");
