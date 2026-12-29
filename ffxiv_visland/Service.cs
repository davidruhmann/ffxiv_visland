using Dalamud.IoC;
using clib;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using System;
using visland.Gathering;
using visland.Helpers;
using visland.IPC;
using visland.Pasture.RareAnimals;

namespace visland;

public class Service {
    [PluginService] public static IDalamudPluginInterface Interface { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider Hook { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IToastGui ToastGui { get; private set; } = null!;
    [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] public static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] public static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IAetheryteList AetheryteList { get; private set; } = null!;
    [PluginService] public static IPlayerState PlayerState { get; private set; } = null!;

    public static Configuration Config { get; private set; } = null!;
    public static NavmeshIPC Navmesh { get; private set; } = null!;
    public static VislandIPC Visland { get; private set; } = null!;
    public static GatherRouteExec RouteExec { get; private set; } = null!;
    internal static RareAnimalCapture RareAnimalCapture { get; private set; } = null!;

    private static bool _clibInitialized;

    public static void Init(IDalamudPluginInterface pi, IDalamudPlugin plugin) {
        pi.Create<Service>();
        try {
            // Movement tasks run individually; the global clib automation scheduler is unnecessary.
            CLibMain.Init(pi, plugin);
            _clibInitialized = true;
            Config = new();
            Config.Initialize(pi.ConfigFile);
            Navmesh = new NavmeshIPC();
            RouteExec = new GatherRouteExec();
            RareAnimalCapture = new();
            Visland = new VislandIPC();
        }
        catch (Exception ex) {
            Log.Error(ex, $"Error initialising {nameof(Service)}");
            Dispose();
            throw;
        }
    }

    public static void Dispose() {
        try {
            RareAnimalCapture?.Dispose();
            RouteExec?.Dispose();
            Navmesh?.Dispose();
            Config?.Dispose();
        }
        finally {
            if (_clibInitialized) {
                _clibInitialized = false;
                CLibMain.Dispose();
            }
        }
    }
}
