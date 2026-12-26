using System;
using System.Linq;
using System.Text;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using AgentId = Dalamud.Game.Agent.AgentId;
using AddonText = Lumina.Excel.Sheets.Addon;
using MobHuntOrder = Lumina.Excel.Sheets.MobHuntOrder;
using MobHuntOrderType = Lumina.Excel.Sheets.MobHuntOrderType;
using TreasureHuntRank = Lumina.Excel.Sheets.TreasureHuntRank;

namespace DailyToDo;

/// <summary>
/// Lit l'avancement directement dans le jeu. Les sources de données sont celles qu'utilise DailyDuty
/// (MidoriKami) ; le code est propre à DailyToDo. Aucune action n'est envoyée au jeu.
/// </summary>
internal sealed unsafe class Detector : IDisposable
{
    private const uint CactpotBroker = 1010445; // croupier du Mini Cactpot, au Gold Saucer
    private const int CactpotTickets = 3;
    private const uint JumboBroker = 1010446; // guichet du Méga Cactpot, au Gold Saucer
    private const short JumboScene = 9;       // la scène qui porte les numéros des trois tickets
    private const uint JumboNoTicket = 10000;
    private const int SocietyAllowances = 12;

    // Identifiants de la feuille ContentRoulette.
    private static readonly (string Id, byte Roulette)[] Roulettes =
    {
        ("level", 1), ("story", 3), ("expert", 5), ("trial", 6), ("front", 7), ("alliance", 15), ("normal", 17),
    };

    // Contrats de chasse quotidiens (type 1 de MobHuntOrderType), dans l'ordre interne du jeu.
    private static readonly byte[] DailyHuntMarks = { 0, 1, 2, 3, 6, 7, 8, 10, 11, 12, 14, 15, 16, 18, 19, 20 };

    private readonly Hook<EventFramework.Delegates.ProcessEventPlay>? eventHook;
    private readonly ExcelSheet<MobHuntOrderType> huntTypes;
    private readonly SubrowExcelSheet<MobHuntOrder> huntOrders;

    private readonly System.Collections.Generic.HashSet<uint> treasureMaps;
    private DateTimeOffset? treasureGathered; // récolte d'une carte vue dans le journal, pas encore appliquée

    private int ticketsOpened;          // fenêtres de Mini Cactpot ouvertes depuis la dernière lecture
    private int cactpotRemaining = -1;  // tickets restants annoncés par le croupier, -1 si rien de neuf

    private int jumboTickets = -1;      // tickets du Méga Cactpot annoncés au guichet, -1 si rien de neuf
    private int jumboBought;            // tickets achetés depuis la dernière lecture
    private readonly string jumboTitle, miniTitle, allBought; // textes du jeu, dans sa langue
    private long windowOpened;          // ouverture de la fenêtre « Gold Saucer », 0 si fermée
    private bool windowRead;
    private bool jumboChosen;           // numéro choisi, en attente du « Oui »

    public Detector()
    {
        huntTypes = Plugin.Data.GetExcelSheet<MobHuntOrderType>();
        huntOrders = Plugin.Data.GetSubrowExcelSheet<MobHuntOrder>();
        var words = Plugin.Data.GetExcelSheet<AddonText>();
        jumboTitle = Word(9352);
        miniTitle = Word(9358);
        allBought = Word(9359);
        string Word(uint row) => words.GetRowOrDefault(row)?.Text.ExtractText().Trim() ?? "";
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreSetup, "LotteryDaily", OnTicket);
        Plugin.AgentLifecycle.RegisterListener(AgentEvent.PreReceiveEvent, AgentId.LotteryWeekly, OnJumbo);
        // Objets « carte au trésor » : ceux que la feuille TreasureHuntRank associe à un rang de carte.
        treasureMaps = Plugin.Data.GetExcelSheet<TreasureHuntRank>()
                                  .Select(rank => rank.ItemName.RowId)
                                  .Where(id => id != 0)
                                  .ToHashSet();
        Plugin.Chat.LogMessage += OnLogMessage;
        try
        {
            eventHook = Plugin.Interop.HookFromAddress<EventFramework.Delegates.ProcessEventPlay>(
                EventFramework.MemberFunctionPointers.ProcessEventPlay, OnEventPlay);
            eventHook.Enable();
        }
        catch (Exception ex)
        {
            // Sans ce crochet, seuls les tickets ouverts sont comptés.
            Plugin.Log.Warning(ex, "Écoute des guichets du Cactpot indisponible.");
        }
    }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreSetup, "LotteryDaily", OnTicket);
        Plugin.AgentLifecycle.UnregisterListener(AgentEvent.PreReceiveEvent, AgentId.LotteryWeekly, OnJumbo);
        Plugin.Chat.LogMessage -= OnLogMessage;
        eventHook?.Dispose();
    }

    /// <summary>Oublie ce qui a été vu pour le personnage précédent.</summary>
    public void Clear()
    {
        ticketsOpened = 0;
        cactpotRemaining = -1;
        jumboTickets = -1;
        jumboBought = 0;
        jumboChosen = false;
        treasureGathered = null;
    }

    /// <summary>
    /// Message « Vous obtenez … » (journal 1049 ou 1050, premier nombre = objet) pendant une récolte :
    /// si l'objet est une carte au trésor, la récolte du jour est faite. Même repère que DailyDuty.
    /// </summary>
    private void OnLogMessage(ILogMessage message)
    {
        try
        {
            if (message.LogMessageId is not (1049 or 1050)) return;
            if (!Plugin.Condition[ConditionFlag.ExecutingGatheringAction]) return;
            if (!message.TryGetIntParameter(0, out var itemId) || itemId <= 0) return;
            if (treasureMaps.Contains((uint)itemId))
                treasureGathered = DateTimeOffset.UtcNow;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Lecture du journal de récolte impossible.");
        }
    }

    private void OnTicket(AddonEvent type, AddonArgs args) => ticketsOpened++;

    /// <summary>Achat d'un ticket du Méga Cactpot : le numéro est choisi (0), puis confirmé par « Oui » (5). Même repère que DailyDuty.</summary>
    private void OnJumbo(AgentEvent type, AgentArgs args)
    {
        try
        {
            if (args is not AgentReceiveEventArgs { ValueCount: > 0 } received || received.AtkValues == 0) return;
            var value = ((AtkValue*)received.AtkValues)->Int;
            if (received.EventKind == 0 && value >= 0)
                jumboChosen = true;
            else if (received.EventKind == 5)
            {
                if (value == 0 && jumboChosen) jumboBought++;
                jumboChosen = false;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Lecture de l'achat du Méga Cactpot impossible.");
        }
    }

    private void OnEventPlay(EventFramework* framework, GameObject* gameObject, EventId eventId, short scene,
                             ulong sceneFlags, uint* sceneData, byte sceneDataCount)
    {
        eventHook!.Original(framework, gameObject, eventId, scene, sceneFlags, sceneData, sceneDataCount);
        try
        {
            // En parlant au croupier, la scène porte le nombre de tickets restants. Sans cette donnée, il n'en reste plus.
            if (gameObject != null && gameObject->BaseId == CactpotBroker)
                cactpotRemaining = sceneDataCount == 5 && sceneData != null ? (int)sceneData[4] : 0;

            if (gameObject != null && gameObject->BaseId == JumboBroker && scene == JumboScene && sceneData != null && sceneDataCount >= 5)
            {
                var tickets = 0;
                for (var i = 2; i < 5; i++)
                    if (sceneData[i] != JumboNoTicket) tickets++;
                jumboTickets = tickets;
                jumboBought = 0; // déjà comptés dans ce que le guichet annonce
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Lecture des guichets du Cactpot impossible.");
        }
    }

    public bool Read(Agenda agenda, DateTimeOffset now)
    {
        Entry? Find(string id) => agenda.Items.FirstOrDefault(x => x.Id == id);
        var changed = agenda.RestoreDetectedGoals();

        if (Find("mini") is { } mini)
        {
            if (cactpotRemaining >= 0)
            {
                changed |= mini.Sync(CactpotTickets - Math.Min(cactpotRemaining, CactpotTickets));
                cactpotRemaining = -1;
            }
            if (ticketsOpened > 0)
            {
                changed |= mini.Sync(mini.Count + ticketsOpened);
                ticketsOpened = 0;
            }
        }

        if (Find(Agenda.JumboId) is { } jumbo)
        {
            if (ReadGoldSaucerWindow() is { } bought)
                changed |= jumbo.Sync(bought);
            if (jumboTickets >= 0)
            {
                changed |= jumbo.Sync(jumboTickets);
                jumboTickets = -1;
            }
            if (jumboBought > 0)
            {
                changed |= jumbo.Sync(jumbo.Count + jumboBought);
                jumboBought = 0;
            }
        }

        var content = InstanceContent.Instance();
        if (content != null)
            foreach (var (id, roulette) in Roulettes)
                if (Find(id) is { } entry)
                    changed |= entry.Sync(content->IsRouletteComplete(roulette) ? entry.Goal : 0);

        var quests = QuestManager.Instance();
        if (quests != null && Find("society") is { } society)
        {
            var left = quests->GetBeastTribeAllowance();
            if (left <= SocietyAllowances)
                changed |= society.Sync(SocietyAllowances - (int)left);
        }

        var hunt = MobHunt.Instance();
        if (hunt != null && Find("hunt") is { } bills)
        {
            var taken = 0;
            var finished = 0;
            foreach (var mark in DailyHuntMarks)
            {
                // Le contrat du jour est celui qui est proposé aujourd'hui et qui a été pris.
                var obtained = hunt->GetObtainedHuntOrderRowId(mark);
                if (obtained <= 0 || obtained != hunt->GetAvailableHuntOrderRowId(mark)) continue;
                taken++;
                if (HuntComplete(hunt, mark)) finished++;
            }
            if (taken > 0)
                changed |= bills.Sync(finished == taken ? bills.Goal : 0);
        }

        var gc = AgentGrandCompanySupply.Instance();
        if (gc != null && gc->IsAgentActive() && gc->ItemArray != null && gc->NumItems >= 11)
        {
            var craft = 0;
            var gather = 0;
            for (var i = 0; i < 11; i++)
            {
                ref var item = ref gc->ItemArray[i];
                if (item.ClassJobId != i + 8 || item.ItemId == 0 || item.IsTurnInAvailable) continue;
                if (i < 8) craft++; else gather++;
            }
            // Une livraison faite ne se défait pas dans la journée : une fenêtre ouverte sur un seul onglet, ou pas encore
            // remplie, ne doit pas faire redescendre le compteur.
            if (Find("craft") is { } c && craft > c.Count) changed |= c.Sync(craft);
            if (Find("gather") is { } g && gather > g.Count) changed |= g.Sync(gather);
        }

        // Commandes spéciales : le compteur de la semaine est lu à tout moment, comme dans DailyDuty, et non plus seulement
        // quand la fenêtre d'un client est chargée (la dernière livraison la ferme, et elle n'était jamais relue).
        // Il ne peut que monter pendant une semaine : une lecture plus basse, faite avant que le jeu ait reçu ses données,
        // est ignorée. La date de renouvellement lue doit être celle de cette semaine.
        var supply = SatisfactionSupplyManager.Instance();
        if (supply != null && supply->GetResetDateTime() == Clock.Next(Cycle.Weekly, now).UtcDateTime &&
            Find("special") is { } special)
        {
            var used = supply->GetUsedAllowances();
            if (used > special.Count)
                changed |= special.Sync(used);
        }

        var player = PlayerState.Instance();
        if (player != null && Find("tails") is { } tails)
        {
            // Un carnet pris cette semaine expire dans plus de 7 jours. Rendu, il n'est plus en poche.
            var expire = player->GetWeeklyBingoExpireUnixTimestamp();
            var thisWeek = expire > 0 && now.ToUnixTimeSeconds() <= expire - 7L * 24 * 3600;
            if (thisWeek && (!player->HasWeeklyBingoJournal || player->WeeklyBingoNumPlacedStickers >= 9))
                changed |= tails.Observe(tails.Goal);
        }

        if (treasureGathered is { } gatheredAt)
        {
            changed |= agenda.TreasureGathered(gatheredAt);
            treasureGathered = null;
        }

        changed |= ReadRetainers(agenda);
        changed |= agenda.SyncRetainers(now);

        var doma = DomanEnclaveManager.Instance();
        if (doma != null && doma->State.Allowance > 0 && Find("doma") is { } enclave)
            changed |= enclave.Sync(doma->State.Donated >= doma->State.Allowance ? enclave.Goal : 0);

        return changed;
    }

    /// <summary>
    /// Fenêtre « Gold Saucer » du menu Personnage, tant qu'elle est ouverte : elle donne les tickets de la semaine, même
    /// achetés sans le plugin. Le jeu la remplit un instant après l'ouverture, d'où la lecture répétée.
    /// </summary>
    private int? ReadGoldSaucerWindow()
    {
        var window = Plugin.GameGui.GetAddonByName("GSInfoGeneral");
        if (window.IsNull || !window.IsReady || !window.IsVisible)
        {
            windowOpened = 0;
            windowRead = false;
            return null;
        }
        if (windowOpened == 0) windowOpened = Environment.TickCount64;

        var texts = new System.Collections.Generic.List<WindowText>();
        Collect(&((AtkUnitBase*)window.Address)->UldManager, texts, 0);
        var bought = GoldSaucerWindow.JumboBought(texts, jumboTitle, miniTitle, allBought);
        if (bought == null && !windowRead && Environment.TickCount64 - windowOpened > 5000)
            Plugin.Log.Warning("Tickets du Méga Cactpot introuvables dans la fenêtre Gold Saucer : " +
                               string.Join(" ; ", texts.Select(t => $"{t.X:0},{t.Y:0} {t.Text}")));
        windowRead |= bought != null || Environment.TickCount64 - windowOpened > 5000;
        return bought;
    }

    /// <summary>Tous les textes visibles d'une fenêtre, y compris dans ses composants.</summary>
    private static void Collect(AtkUldManager* manager, System.Collections.Generic.List<WindowText> texts, int depth)
    {
        if (depth > 6 || manager->NodeList == null) return;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !Shown(node)) continue;
            if ((ushort)node->Type >= 1000)
            {
                var component = ((AtkComponentNode*)node)->Component;
                if (component != null) Collect(&component->UldManager, texts, depth + 1);
            }
            else if (node->Type == NodeType.Text)
            {
                var text = new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(((AtkTextNode*)node)->NodeText.AsSpan()).ExtractText();
                if (text.Length > 0) texts.Add(new WindowText(node->ScreenX, node->ScreenY, text));
            }
        }
    }

    private static bool Shown(AtkResNode* node)
    {
        for (; node != null; node = node->ParentNode)
            if (!node->IsVisible()) return false;
        return true;
    }

    /// <summary>
    /// Copie l'état des servants quand le jeu l'a chargé. Entre deux lectures, les heures de fin suffisent
    /// à savoir qui a terminé, même loin d'une cloche d'appel.
    /// </summary>
    private static bool ReadRetainers(Agenda agenda)
    {
        var manager = RetainerManager.Instance();
        if (manager == null || !manager->IsReady) return false;
        var count = manager->GetRetainerCount();
        if (count == 0) return false;

        var seen = new System.Collections.Generic.List<RetainerState>(count);
        for (uint i = 0; i < count; i++)
        {
            var retainer = manager->GetRetainerBySortedIndex(i);
            // Un servant sans classe ne peut pas partir en mission ; un servant désactivé n'est pas utilisable.
            if (retainer == null || retainer->RetainerId == 0 || !retainer->Available || retainer->ClassJob == 0) continue;
            var raw = retainer->Name;
            var length = raw.IndexOf((byte)0);
            seen.Add(new RetainerState
            {
                Name = Encoding.UTF8.GetString(length < 0 ? raw : raw[..length]),
                Venture = retainer->VentureId,
                Complete = retainer->VentureComplete,
            });
        }

        var same = seen.Count == agenda.Retainers.Count && seen.Zip(agenda.Retainers).All(p =>
            p.First.Name == p.Second.Name && p.First.Venture == p.Second.Venture && p.First.Complete == p.Second.Complete);
        if (same) return false;
        agenda.Retainers = seen;
        return true;
    }

    private bool HuntComplete(MobHunt* hunt, byte mark)
    {
        var type = huntTypes.GetRowOrDefault(mark);
        if (type == null) return false;
        var row = type.Value.OrderStart.RowId + hunt->ObtainedMarkId[mark] - 1u;
        for (ushort target = 0; target < 5; target++)
        {
            MobHuntOrder order;
            try { order = huntOrders.GetSubrow(row, target); }
            catch (ArgumentOutOfRangeException) { break; }
            if (hunt->CurrentKills[mark][target] < order.NeededKills) return false;
        }
        return true;
    }
}
