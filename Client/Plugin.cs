using System;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using SPTushonka.Reflection.Patching;

namespace LinearRaidTime.Client;

[BepInPlugin("com.mrbox15.linearraidtime", "Linear Raid Time", "1.0.0")]
[BepInDependency("com.sptushonka.core")]
public class Plugin : BasePlugin
{
    internal static ManualLogSource LogSource;

    public override void Load()
    {
        LogSource = Log;

        var panelMethods = TimePanelPatch.FindTargets();
        if (panelMethods.Count == 0)
        {
            Log.LogError("The time panel was not found, the menu will still show two times");
        }

        foreach (var method in panelMethods)
        {
            TryEnable(new TimePanelPatch(method));
        }

        TryEnable(new RaidCreatePatch());
        TryEnable(new RaidStartPatch());
        TryEnable(new TransitPatch());
    }

    private void TryEnable(ModulePatch patch)
    {
        try
        {
            patch.Enable();
        }
        catch (Exception e)
        {
            Log.LogError($"{patch.GetType().Name} was not applied: {e.Message}");
        }
    }
}
