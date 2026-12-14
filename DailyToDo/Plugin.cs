using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace DailyToDo;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public Dictionary<ulong, Agenda> Characters { get; set; } = new();
    public bool OpenOnLogin { get; set; }
}

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface Pi { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IPlayerState Player { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly WindowSystem windows = new("Powerl3ssDailyToDo");
    private readonly Planner window;
    internal readonly Configuration Config;
    internal Agenda? Current { get; private set; }
    private ulong character;
    private long nextRead;
    private bool ticketCounted;
    private readonly bool hasCommand;
    private readonly bool hasAlias;

    public Plugin()
    {
        Config = Pi.GetPluginConfig() as Configuration ?? new();
        window = new Planner(this);
        windows.AddWindow(window);
        hasAlias = Commands.AddHandler("/ptodo", new CommandInfo(Toggle) { HelpMessage = "Ouvrir le carnet de Powerl3ss." });
        hasCommand = Commands.AddHandler("/dailytodo", new CommandInfo(Toggle) { HelpMessage = "Afficher ou masquer DailyToDo." });
        Pi.UiBuilder.Draw += windows.Draw;
        Pi.UiBuilder.OpenMainUi += Open;
        Pi.UiBuilder.OpenConfigUi += Settings;
        Framework.Update += Update;
    }

    private void Open() => window.IsOpen = true;
    private void Settings() { window.Edit = true; Open(); }
    private void Toggle(string command, string args) => window.Toggle();
    internal void Save() => Pi.SavePluginConfig(Config);

    private void Update(IFramework framework)
    {
        var id = Player.IsLoaded ? Player.ContentId : 0UL;
        var dirty = false;
        if (id != character)
        {
            character = id;
            ticketCounted = false;
            Current = null;
            window.Clear();
            if (id == 0) return;
            if (!Config.Characters.TryGetValue(id, out var agenda))
            {
                Config.Characters[id] = agenda = Agenda.Create();
                dirty = true;
            }
            Current = agenda;
            if (Config.OpenOnLogin) Open();
            nextRead = 0;
        }
        if (Current == null || Environment.TickCount64 < nextRead) return;
        nextRead = Environment.TickCount64 + 200;
        var now = DateTimeOffset.UtcNow;
        dirty |= Current.Refresh(now);
        if (Current.Auto)
        {
            try { dirty |= Observe(Current, now); }
            catch (Exception ex)
            {
                Log.Error(ex, "Lecture des activités interrompue.");
                Current.Auto = false;
                dirty = true;
            }
        }
        if (dirty) Save();
    }

    private unsafe bool Observe(Agenda agenda, DateTimeOffset now)
    {
        Entry Find(string id) => agenda.Items.First(x => x.Id == id);
        var changed = false;
        var lottery = AgentLotteryDaily.Instance();
        if (lottery == null || !lottery->IsAgentActive() || lottery->Status < 3)
            ticketCounted = false;
        else if (!ticketCounted && lottery->Status is 3 or 4)
        {
            ticketCounted = true;
            var mini = Find("mini");
            changed |= mini.Set(mini.Count + 1);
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
            changed |= Find("craft").Observe(craft);
            changed |= Find("gather").Observe(gather);
        }

        var manager = SatisfactionSupplyManager.Instance();
        if (manager != null && manager->CurrentNpcInitDone &&
            manager->GetResetDateTime() == Clock.Next(Cycle.Weekly, now).UtcDateTime)
            changed |= Find("special").Observe(manager->GetUsedAllowances());
        return changed;
    }

    public void Dispose()
    {
        Framework.Update -= Update;
        Pi.UiBuilder.Draw -= windows.Draw;
        Pi.UiBuilder.OpenMainUi -= Open;
        Pi.UiBuilder.OpenConfigUi -= Settings;
        if (hasCommand) Commands.RemoveHandler("/dailytodo");
        if (hasAlias) Commands.RemoveHandler("/ptodo");
        windows.RemoveAllWindows();
    }
}
