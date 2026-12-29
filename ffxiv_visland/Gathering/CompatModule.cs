using FFXIVClientStructs.FFXIV.Client.Game.MJI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using visland.Helpers;

namespace visland.Gathering;

internal static unsafe class CompatModule {
    public static void EnsureCompatibility(GatherRouteDB routeDB, bool ensureGatherMode = true) {
        if (ensureGatherMode && routeDB.GatherModeOnStart && Player.IsOnIsland) {
            if (MJIManager.Instance()->CurrentMode != 1) {
                if (Utils.TryGetReadyAddon("MJIHud", out var hud))
                    Utils.FireCallback(hud, false, 11, 0);
                if (Utils.TryGetReadyAddon("ContextIconMenu", out var menu))
                    Utils.FireCallback(menu, false, 0, 1, 82042, 0, 0);
            }
            if (Utils.TryGetReadyAddon("ContextIconMenu", out var menuToClose))
                Utils.FireCallback(menuToClose, false, -1);
        }
        OverrideAFK.ResetTimers();
    }
}
