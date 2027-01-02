using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace LinearRaidTime.Client;

[BepInPlugin("com.mrbox15.linearraidtime", "Linear Raid Time", "1.1.1")]
[BepInDependency("com.sptushonka.core")]
[BepInDependency(FikaSupport.Fika, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(ForecasterSupport.Forecaster, BepInDependency.DependencyFlags.SoftDependency)]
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

        if (FikaSupport.IsOn)
        {
            Log.LogInfo("Fika found, following the group rules of the server");
            TryEnable(new FikaHostTransitPatch());
            TryEnable(new FikaClientTransitPatch());
        }

        if (ForecasterSupport.IsOn)
        {
            Log.LogInfo("Forecaster found, its weather follows the clock of this mod");
            TryEnable(new ForecasterTimePatch());
            TryEnable(new ForecasterSpeedPatch());
            TryEnable(new ForecasterLockPatch());
        }
    }

    /// <summary>Only for the mods in the dependencies above, those are loaded before this one</summary>
    internal static bool IsInstalled(string mod)
    {
        return IL2CPPChainloader.Instance.Plugins.ContainsKey(mod);
    }

    /// <summary>A method of another mod, null when an update of that mod renamed it</summary>
    internal static MethodBase FindMethod(string mod, string type, string method)
    {
        var assembly = IL2CPPChainloader.Instance.Plugins[mod].Instance?.GetType().Assembly;
        return AccessTools.DeclaredMethod(assembly?.GetType(type), method);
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
