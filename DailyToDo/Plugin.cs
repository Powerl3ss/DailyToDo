using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace DailyToDo;

[Serializable]
public sealed class Configuration : IPluginConfiguration, IThemeConfig
{
    // --- Thème (voir ThemeLink) ---
    public string ThemeName { get; set; } = "Carbone";
    public bool ThemeAlone { get; set; }
    public long ThemeStamp { get; set; }

    public int Version { get; set; } = 2;
    public Dictionary<ulong, Agenda> Characters { get; set; } = new();

    // --- HUD, commun à tous les personnages ---
    public bool HudVisible { get; set; } = true;
    public bool HudLocked { get; set; }
    public bool HudClickThrough { get; set; }
    public bool HudCollapsed { get; set; }
    public float HudOpacity { get; set; } = 0.97f;
    public float FontSize { get; set; } = 16f;
    public bool TextOutline { get; set; } = true;
    public float OutlineStrength { get; set; } = 0.90f;
    public bool HudBorder { get; set; } = true;

    // --- Apparence commune aux plugins (voir SharedLook) ---
    public int Theme { get; set; } // 1 : apparence du thème Carbone appliquée
    public bool SharedLook { get; set; }
    public long LookStamp { get; set; } // date du dernier changement, pour que le plus récent gagne

    public bool HideInCombat { get; set; }
    public bool HideInDuty { get; set; }
    public bool ShowCategories { get; set; } = true;
}

public sealed class Plugin : IDalamudPlugin
{
    private readonly ThemeLink theme;
    [PluginService] internal static IDalamudPluginInterface Pi { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IPlayerState Player { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IAgentLifecycle AgentLifecycle { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;

    private readonly WindowSystem windows = new("Powerl3ssDailyToDo");
    private readonly HudWindow hud;
    private readonly SettingsWindow settings;
    internal readonly Configuration Config;
    internal readonly SharedLook Look;
    internal Agenda? Current { get; private set; }
    private ulong character;
    private long nextRead;
    private long readyAt;
    private readonly Detector detector;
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

        detector = new Detector();
        // Infobulles et menus au style commun de BetterChat, teintés de la couleur d'accent.
        Tip.Fonts.Init(Pi.UiBuilder.FontAtlas);
        theme = new ThemeLink(Pi, Config, Save);
        Look = new SharedLook(Pi, Config, Save);
        hud = new HudWindow(this);
        settings = new SettingsWindow(this);
        windows.AddWindow(hud);
        windows.AddWindow(settings);
        hasAlias = Commands.AddHandler("/ptodo", new CommandInfo(OnCommand) { HelpMessage = "Comme /dailytodo." });
        hasCommand = Commands.AddHandler("/dailytodo", new CommandInfo(OnCommand)
        {
            HelpMessage = "Afficher ou masquer le HUD. « /dailytodo config » ouvre les réglages, « /dailytodo lock » verrouille la position.",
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
        settings.OpenAt(goals ? 0 : 1);
    }

    internal void ResetHudPosition() => hud.ResetPosition();

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "config":
            case "reglages":
            case "réglages":
            case "settings":
                ToggleSettings();
                break;
            case "lock":
            case "verrou":
                Config.HudLocked = !Config.HudLocked;
                Save();
                Common.Locked(Chat, "DailyToDo", Config.HudLocked);
                break;
            case "":
                ToggleHud();
                break;
            default:
                Common.Unknown(Chat, "DailyToDo", command, args, "config", "lock");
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
            Current = null;
            detector.Clear();
            settings.Clear();
            hud.Clear();
            if (id == 0) return;
            if (!Config.Characters.TryGetValue(id, out var agenda))
            {
                Config.Characters[id] = agenda = Agenda.Create();
                dirty = true;
            }
            dirty |= agenda.EnsureBuiltIns();
            Clock.Region = Player.HomeWorld.ValueNullable?.DataCenter.ValueNullable?.Region.RowId ?? 3;
            Current = agenda;
            nextRead = 0;
            // Juste après la connexion, certaines données du jeu ne sont pas encore arrivées : on les laisse s'installer.
            readyAt = Environment.TickCount64 + 5000;
        }
        if (Current == null || Environment.TickCount64 < nextRead) return;
        nextRead = Environment.TickCount64 + 200;
        var now = DateTimeOffset.UtcNow;
        dirty |= Current.Refresh(now);
        dirty |= Current.SyncTreasure(now);
        if (Current.Auto && Environment.TickCount64 >= readyAt)
        {
            try { dirty |= detector.Read(Current, now); }
            catch (Exception ex)
            {
                Log.Error(ex, "Lecture des activités interrompue.");
                Current.Auto = false;
                dirty = true;
            }
        }
        if (dirty) Save();
    }

    internal static bool HiddenByGame => Common.HiddenByGame(Condition);
    internal static bool InCombat => Common.InCombat(Condition);
    internal static bool InDuty => Common.InDuty(Condition);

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
        Look.Dispose();
        hud.Dispose();
        theme.Dispose();
        Tip.Fonts.Dispose();
    }
}
