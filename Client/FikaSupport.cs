using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using SPTushonka.Reflection.Patching;

namespace LinearRaidTime.Client;

/// <summary>
///     Only does something when Fika is installed. Fika is found by name: the mod builds, loads and works without it.
///     The group rules are on the server, all that is needed here is a transit that takes everyone to the same Factory.
/// </summary>
internal static class FikaSupport
{
    internal const string Fika = "com.fika.core";

    public static bool IsOn { get; } = Plugin.IsInstalled(Fika);

    /// <summary>The server decides once for the whole group</summary>
    public static void ChooseFactory(TransitPoint point)
    {
        try
        {
            if (point.parameters.location != TransitPatch.DayFactory)
            {
                return;
            }

            if (ServerClock.IsGroupGoingToNightFactory())
            {
                point.parameters.location = TransitPatch.NightFactory;
            }

            Plugin.LogSource.LogInfo($"Transit with Fika goes to {point.parameters.location}");
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"Transit with Fika: {e}");
        }
    }
}

/// <summary>The host's transit, Fika has its own code for it</summary>
public class FikaHostTransitPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return Plugin.FindMethod(FikaSupport.Fika, "Fika.Core.Main.HostClasses.FikaHostTransitController", "Transit");
    }

    /// <param name="__0">The transit point</param>
    [PatchPrefix]
    public static void Prefix(TransitPoint __0)
    {
        FikaSupport.ChooseFactory(__0);
    }
}

/// <summary>The transit of everyone who joined the host</summary>
public class FikaClientTransitPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return Plugin.FindMethod(FikaSupport.Fika, "Fika.Core.Main.ClientClasses.ClientTransitController", "HandleClientExtract");
    }

    /// <param name="__0">The id of the transit point</param>
    [PatchPrefix]
    public static void Prefix(int __0)
    {
        try
        {
            var controller = Singleton<GameWorld>.Instance.TransitController.TryCast<TransitController>();
            if (controller != null && controller.pointsById.TryGetValue(__0, out var point))
            {
                FikaSupport.ChooseFactory(point);
            }
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"Transit with Fika: {e}");
        }
    }
}
