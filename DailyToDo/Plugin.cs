using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Game.ClientState.Conditions;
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
    public int Version { get; set; } = 2;
    public Dictionary<ulong, Agenda> Characters { get; set; } = new();

    // --- HUD, commun à tous les personnages ---
    public bool HudVisible { get; set; } = true;
    public bool HudLocked { get; set; }
    public bool HudClickThrough { get; set; }
    public bool HudCollapsed { get; set; }
    public float HudOpacity { get; set; } = 0.78f;
    public float FontSize { get; set; } = 16f;
    public bool TextOutline { get; set; } = true;
    public bool HudBorder { get; set; } = true;
    public bool HideInCombat { get; set; }
    public bool HideInDuty { get; set; }
    public bool ShowCountdowns { get; set; } = true;
    public Vector4 AccentColor { get; set; } = new(0.30f, 0.65f, 1.00f, 1.00f);
}

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface Pi { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IPlayerState Player { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly WindowSystem windows = new("Powerl3ssDailyToDo");
    private readonly HudWindow hud;
    private readonly SettingsWindow settings;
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
        if (Config.Version < 2)
        {
            // 0.1 : le carnet était une fenêtre classique. Il devient un HUD affiché d'office.
            Config.Version = 2;
            Config.HudVisible = true;
            Save();
        }

        hud = new HudWindow(this);
        settings = new SettingsWindow(this);
        windows.AddWindow(hud);
        windows.AddWindow(settings);
        hasAlias = Commands.AddHandler("/ptodo", new CommandInfo(OnCommand) { HelpMessage = "Comme /dailytodo." });
        hasCommand = Commands.AddHandler("/dailytodo", new CommandInfo(OnCommand)
        {
            HelpMessage = "Afficher ou masquer le HUD. « /dailytodo config » ouvre les réglages.",
        });
        Pi.UiBuilder.Draw += windows.Draw;
        Pi.UiBuilder.OpenMainUi += ToggleHud;
        Pi.UiBuilder.OpenConfigUi += ToggleSettings;
        Framework.Update += Update;
    }

    internal void Save() => Pi.SavePluginConfig(Config);

    internal void ToggleHud()
    {
        Config.HudVisible = !Config.HudVisible;
        Save();
    }

    internal void ToggleSettings() => settings.Toggle();

    internal void OpenSettings(bool goals)
    {
        settings.ShowGoals = goals;
        settings.IsOpen = true;
    }

    internal void ResetHudPosition() => hud.ResetPosition();

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "config":
            case "reglages":
            case "réglages":
                ToggleSettings();
                break;
            case "lock":
            case "verrou":
                Config.HudLocked = !Config.HudLocked;
                Save();
                break;
            default:
                ToggleHud();
                break;
        }
    }

    private void Update(IFramework framework)
    {
        var id = Player.IsLoaded ? Player.ContentId : 0UL;
        var dirty = false;
        if (id != character)
        {
            character = id;
            ticketCounted = false;
            Current = null;
            settings.Clear();
            hud.Clear();
            if (id == 0) return;
            if (!Config.Characters.TryGetValue(id, out var agenda))
            {
                Config.Characters[id] = agenda = Agenda.Create();
                dirty = true;
            }
            Current = agenda;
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
        Entry? Find(string id) => agenda.Items.FirstOrDefault(x => x.Id == id);
        var changed = false;
        var lottery = AgentLotteryDaily.Instance();
        if (lottery == null || !lottery->IsAgentActive() || lottery->Status < 3)
            ticketCounted = false;
        else if (!ticketCounted && lottery->Status is 3 or 4 && Find("mini") is { } mini)
        {
            ticketCounted = true;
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
            if (Find("craft") is { } c) changed |= c.Observe(craft);
            if (Find("gather") is { } g) changed |= g.Observe(gather);
        }

        var manager = SatisfactionSupplyManager.Instance();
        if (manager != null && manager->CurrentNpcInitDone &&
            manager->GetResetDateTime() == Clock.Next(Cycle.Weekly, now).UtcDateTime &&
            Find("special") is { } special)
            changed |= special.Observe(manager->GetUsedAllowances());
        return changed;
    }

    /// <summary>Écran de chargement ou cinématique : le HUD s'efface comme le reste de l'interface du jeu.</summary>
    internal static bool HiddenByGame =>
        Condition[ConditionFlag.OccupiedInCutSceneEvent] ||
        Condition[ConditionFlag.WatchingCutscene] ||
        Condition[ConditionFlag.WatchingCutscene78] ||
        Condition[ConditionFlag.BetweenAreas] ||
        Condition[ConditionFlag.BetweenAreas51];

    internal static bool InCombat => Condition[ConditionFlag.InCombat];

    internal static bool InDuty =>
        Condition[ConditionFlag.BoundByDuty] ||
        Condition[ConditionFlag.BoundByDuty56] ||
        Condition[ConditionFlag.BoundByDuty95];

    public void Dispose()
    {
        Framework.Update -= Update;
        Pi.UiBuilder.Draw -= windows.Draw;
        Pi.UiBuilder.OpenMainUi -= ToggleHud;
        Pi.UiBuilder.OpenConfigUi -= ToggleSettings;
        if (hasCommand) Commands.RemoveHandler("/dailytodo");
        if (hasAlias) Commands.RemoveHandler("/ptodo");
        windows.RemoveAllWindows();
        settings.Dispose();
        hud.Dispose();
    }
}
