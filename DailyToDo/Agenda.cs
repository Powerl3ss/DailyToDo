using System;
using System.Collections.Generic;
using System.Linq;

namespace DailyToDo;

public enum Cycle { Daily, Company, Weekly, Once }

public static class Clock
{
    public static DateTimeOffset Next(Cycle cycle, DateTimeOffset now)
    {
        if (cycle == Cycle.Once) return DateTimeOffset.MaxValue;
        var date = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        if (cycle == Cycle.Weekly)
        {
            var next = date.AddDays((9 - (int)date.DayOfWeek) % 7).AddHours(8);
            return next > now ? next : next.AddDays(7);
        }
        var reset = date.AddHours(cycle == Cycle.Company ? 20 : 15);
        return reset > now ? reset : reset.AddDays(1);
    }

    /// <summary>Région du monde d'origine (feuille WorldDCGroupType) : elle fixe l'heure du tirage du Méga Cactpot.</summary>
    public static uint Region { get; set; } = 3;

    /// <summary>Échéance d'un objectif : celle de son rythme, sauf le Méga Cactpot, renouvelé à chaque tirage.</summary>
    public static DateTimeOffset Next(Entry entry, DateTimeOffset now) =>
        entry.Id == Agenda.JumboId ? NextDraw(now) : Next(entry.Cycle, now);

    // Heures UTC des tirages, une fois par semaine (mêmes heures que DailyDuty).
    private static DateTimeOffset NextDraw(DateTimeOffset now)
    {
        var (day, hour) = Region switch
        {
            1 or 6 => (DayOfWeek.Saturday, 12), // Japon, Corée
            2 or 7 => (DayOfWeek.Sunday, 2),    // Amérique du Nord
            4 => (DayOfWeek.Saturday, 9),       // Océanie
            5 or 8 => (DayOfWeek.Saturday, 13), // Chine, Taïwan
            _ => (DayOfWeek.Saturday, 19),      // Europe
        };
        var date = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var next = date.AddDays(((int)day - (int)date.DayOfWeek + 7) % 7).AddHours(hour);
        return next > now ? next : next.AddDays(7);
    }
}

/// <summary>Un texte affiché dans une fenêtre du jeu, avec sa place à l'écran.</summary>
public readonly record struct WindowText(float X, float Y, string Text);

/// <summary>
/// Lit les tickets du Méga Cactpot dans la fenêtre « Gold Saucer » (menu Personnage). Le jeu y écrit les billets encore
/// disponibles (« 2/3 »), ou que tous sont pris. Le Mini Cactpot a la même ligne : le titre au-dessus fait la différence.
/// </summary>
public static class GoldSaucerWindow
{
    private const int Tickets = 3;
    private const float SameLine = 8f;
    private static readonly System.Text.RegularExpressions.Regex Allowance = new(@"(?<!\d)([0-3])\s*/\s*3(?!\d)");

    /// <summary>Tickets achetés cette semaine, ou null si la fenêtre ne le dit pas sans ambiguïté.</summary>
    public static int? JumboBought(IReadOnlyCollection<WindowText> texts, string jumboTitle, string miniTitle, string allBought)
    {
        var jumbos = texts.Where(t => t.Text.Trim() == jumboTitle).ToArray();
        if (jumboTitle.Length == 0 || jumbos.Length != 1) return null;
        var jumbo = jumbos[0];
        var minis = texts.Where(t => t.Text.Trim() == miniTitle).ToArray();

        var found = new HashSet<int>();
        foreach (var text in texts)
        {
            if (!Below(text, jumbo) || minis.Any(mini => Below(text, mini) && Closer(mini, jumbo))) continue;
            if (allBought.Length > 0 && text.Text.Trim() == allBought)
                found.Add(Tickets);
            else if (Allowance.Match(text.Text) is { Success: true } match)
                found.Add(Tickets - int.Parse(match.Groups[1].Value));
        }
        return found.Count == 1 ? found.First() : null;

        bool Below(WindowText text, WindowText title) =>
            text.Y >= title.Y - SameLine && (!SideBySide(title) || text.X >= title.X - SameLine);
        // Les deux titres sur la même ligne : les sections sont côte à côte.
        bool SideBySide(WindowText title) => minis.Any(mini => Math.Abs(mini.Y - jumbo.Y) < SameLine) && (title == jumbo || minis.Contains(title));
        bool Closer(WindowText mini, WindowText other) => Math.Abs(mini.Y - other.Y) < SameLine ? mini.X > other.X : mini.Y > other.Y;
    }
}

public sealed class Entry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public Cycle Cycle { get; set; }
    public int Goal { get; set; } = 1;
    public int Count { get; set; }
    public int Observed { get; set; }
    public bool Hidden { get; set; }
    public bool BuiltIn { get; set; }
    public DateTimeOffset Until { get; set; }
    public bool Done => Count >= Goal;

    public bool Refresh(DateTimeOffset now)
    {
        if (Until > now) return false;
        Count = Observed = 0;
        Until = Clock.Next(this, now);
        return true;
    }

    public bool Set(int value)
    {
        var next = Math.Clamp(value, 0, Goal);
        if (Count == next) return false;
        Count = next;
        return true;
    }

    // Valeur lue dans le jeu et qui fait foi : elle remplace le compteur, même à la baisse.
    public bool Sync(int value)
    {
        value = Math.Clamp(value, 0, Goal);
        var changed = Observed != value || Count != value;
        Observed = value;
        Count = value;
        return changed;
    }

    // Une lecture identique ne doit pas annuler une correction manuelle.
    public bool Observe(int value)
    {
        if (value <= Observed || value > Goal) return false;
        Observed = value;
        Set(Math.Max(Count, value));
        return true;
    }
}

/// <summary>Dernier état connu d'un servant : le jeu ne le communique qu'une fois les données des servants chargées.</summary>
public sealed class RetainerState
{
    public string Name { get; set; } = "";
    public ushort Venture { get; set; }
    public long Complete { get; set; } // fin de la mission, en secondes Unix

    public RetainerStatus StatusAt(DateTimeOffset now) =>
        Venture == 0 ? RetainerStatus.Idle : Complete <= now.ToUnixTimeSeconds() ? RetainerStatus.Ready : RetainerStatus.Busy;
}

public enum RetainerStatus { Idle, Ready, Busy }

public sealed class Agenda
{
    public List<Entry> Items { get; set; } = new();
    public bool HideDone { get; set; }
    public bool Auto { get; set; } = true;

    // Objectifs tenus par la détection en jeu : tant qu'elle est active, le joueur ne les coche pas lui-même.
    public static readonly string[] Detected =
    {
        "mini", "level", "expert", "front", "society", "hunt", "craft", "gather", "special",
        "tails", JumboId, "alliance", "trial", "normal", "story", "doma", "retainers", "treasure",
    };

    public const string JumboId = "jumbo";
    public const string RetainersId = "retainers";
    public List<RetainerState> Retainers { get; set; } = new();

    /// <summary>
    /// Les servants occupés comptent comme faits : l'objectif est atteint quand tous sont en mission.
    /// Calculé à partir des heures de fin, il reste juste même loin d'une cloche d'appel.
    /// </summary>
    public bool SyncRetainers(DateTimeOffset now)
    {
        var entry = Items.FirstOrDefault(x => x.Id == RetainersId);
        if (entry == null || Retainers.Count == 0) return false;
        var changed = entry.Goal != Retainers.Count;
        entry.Goal = Retainers.Count;
        changed |= entry.Sync(Retainers.Count(r => r.StatusAt(now) == RetainerStatus.Busy));
        return changed;
    }

    // Quantités d'origine des objectifs du jeu, celles que la détection sait remplir.
    private static readonly Dictionary<string, int> DefaultGoals = Create().Items.ToDictionary(x => x.Id, x => x.Goal);

    /// <summary>
    /// Tant que la détection est active, un objectif du jeu garde sa quantité d'origine : une quantité modifiée
    /// fausserait la lecture. Les servants font exception, leur quantité suit le nombre de servants.
    /// </summary>
    public bool RestoreDetectedGoals()
    {
        var changed = false;
        foreach (var entry in Items)
        {
            if (entry.Id == RetainersId || !IsAutomatic(entry) || !DefaultGoals.TryGetValue(entry.Id, out var goal) || entry.Goal == goal)
                continue;
            entry.Goal = goal;
            entry.Observed = Math.Min(entry.Observed, goal);
            entry.Count = Math.Min(entry.Count, goal);
            changed = true;
        }
        return changed;
    }

    // ------------------------------------------------------------ Carte au trésor
    // Une carte au trésor se récolte une fois toutes les 18 heures réelles, comptées depuis la dernière récolte
    // (même règle que DailyDuty). Ce n'est pas un renouvellement à heure fixe : l'heure de la récolte est gardée.

    public const string TreasureId = "treasure";
    public static readonly TimeSpan TreasureCooldown = TimeSpan.FromHours(18);
    public DateTimeOffset? TreasureAt { get; set; }

    /// <summary>Heure à laquelle une nouvelle carte pourra être récoltée, si une récolte est en cours de délai.</summary>
    public DateTimeOffset? TreasureReady => TreasureAt + TreasureCooldown;

    /// <summary>Une carte vient d'être récoltée : l'objectif est fait pour 18 heures.</summary>
    public bool TreasureGathered(DateTimeOffset at)
    {
        var entry = Items.FirstOrDefault(x => x.Id == TreasureId);
        if (entry == null) return false;
        TreasureAt = at;
        entry.Sync(entry.Goal);
        return true;
    }

    /// <summary>
    /// Tient l'objectif à jour avec le délai : il se décoche 18 heures après la récolte. Coché ou décoché à la main
    /// (détection coupée), l'heure de récolte suit.
    /// </summary>
    public bool SyncTreasure(DateTimeOffset now)
    {
        var entry = Items.FirstOrDefault(x => x.Id == TreasureId);
        if (entry == null) return false;
        if (TreasureAt is { } at && now >= at + TreasureCooldown)
        {
            TreasureAt = null;
            entry.Observed = 0;
            entry.Count = 0;
            return true;
        }
        if (entry.Done && TreasureAt == null)
        {
            TreasureAt = now;
            return true;
        }
        if (!entry.Done && TreasureAt != null)
        {
            TreasureAt = null;
            return true;
        }
        return false;
    }

    /// <summary>Ajoute les objectifs du jeu apparus dans une version plus récente et met à jour les noms changés.</summary>
    public bool EnsureBuiltIns()
    {
        var added = false;
        // Ancien nom, enregistré par les versions précédentes.
        if (Items.FirstOrDefault(x => x.Id == TreasureId && x.Title == "Carte au trésor à récolter") is { } treasure)
        {
            treasure.Title = "Carte au trésor";
            added = true;
        }
        foreach (var entry in Create().Items)
        {
            if (Items.Any(x => x.Id == entry.Id)) continue;
            Items.Add(entry);
            added = true;
        }
        return added;
    }

    public bool IsAutomatic(Entry entry) => Auto && Array.IndexOf(Detected, entry.Id) >= 0;

    public static Agenda Create()
    {
        var a = new Agenda();
        void Add(string id, string label, int goal = 1, Cycle cycle = Cycle.Daily, bool hidden = false)
            => a.Items.Add(new Entry { Id = id, Title = label, Goal = goal, Cycle = cycle, BuiltIn = true, Hidden = hidden });
        Add("mini", "Mini Cactpot", 3);
        Add("level", "Mission aléatoire · Gain de niveaux");
        Add("expert", "Mission aléatoire · Expert");
        Add("front", "Mission aléatoire · Front");
        Add("society", "Quêtes des sociétés alliées", 12);
        Add("hunt", "Contrats de chasse");
        Add("craft", "Livraisons · Artisanat", 8, Cycle.Company);
        Add("gather", "Livraisons · Récolte", 3, Cycle.Company);
        Add("special", "Commandes spéciales", 12, Cycle.Weekly);
        Add("tails", "Carnet de Khloe", 1, Cycle.Weekly);
        Add(JumboId, "Méga Cactpot", 3, Cycle.Weekly);
        Add("alliance", "Mission aléatoire · Raid en alliance", hidden: true);
        Add("trial", "Mission aléatoire · Défis", hidden: true);
        Add("normal", "Mission aléatoire · Raid normal", hidden: true);
        Add("story", "Mission aléatoire · Épopée", hidden: true);
        Add("doma", "Dons à l’enclave de Doma", 1, Cycle.Weekly, true);
        Add(RetainersId, "Missions des servants", 1, Cycle.Once);
        Add(TreasureId, "Carte au trésor", 1, Cycle.Once);
        return a;
    }

    public bool Refresh(DateTimeOffset now)
    {
        var changed = false;
        foreach (var item in Items) changed |= item.Refresh(now);
        return changed;
    }

    // Échange avec la tâche voisine du même rythme : l'ordre des autres rythmes ne bouge pas.
    public bool Move(Entry item, int direction)
    {
        var index = Items.IndexOf(item);
        if (index < 0 || direction == 0) return false;
        var step = Math.Sign(direction);
        for (var i = index + step; i >= 0 && i < Items.Count; i += step)
        {
            if (Items[i].Cycle != item.Cycle) continue;
            (Items[index], Items[i]) = (Items[i], Items[index]);
            return true;
        }
        return false;
    }

    public bool Add(string title, int goal, Cycle cycle, DateTimeOffset now)
    {
        title = title.Trim();
        if (title.Length is 0 or > 80 || goal is < 1 or > 999 ||
            Items.Any(x => x.Title.Equals(title, StringComparison.OrdinalIgnoreCase))) return false;
        Items.Add(new Entry { Title = title, Goal = goal, Cycle = cycle, Until = Clock.Next(cycle, now) });
        return true;
    }
}
