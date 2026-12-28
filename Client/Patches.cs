using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.Interactive;
using EFT.UI;
using EFT.UI.Matchmaker;
using HarmonyLib;
using JsonType;
using SPTushonka.Reflection.Il2Cpp;
using SPTushonka.Reflection.Patching;

namespace LinearRaidTime.Client;

/// <summary>Menu: show one time that stands still and hide the other one</summary>
public class TimePanelPatch : ModulePatch
{
    // Normally only reached by a transit. Mods such as SVM can add it to the map selection, where it offers two times
    private const string Labyrinth = "labyrinth";

    private readonly MethodBase _target;

    public TimePanelPatch(MethodBase target)
        : base("LinearRaidTime.TimePanelPatch")
    {
        _target = target;
    }

    /// <summary>The panel has more than one Set method, every one that receives the raid settings is patched</summary>
    public static List<MethodInfo> FindTargets()
    {
        return AccessTools
            .GetDeclaredMethods(typeof(LocationConditionsPanel))
            .Where(m => m.Name == "Set" && m.GetParameters().Any(p => p.Name == "raidSettings"))
            .ToList();
    }

    protected override MethodBase GetTargetMethod()
    {
        return _target;
    }

    // Before Forecaster, which reads the time and the visible choices from the panel
    [PatchPostfix]
    [HarmonyPriority(Priority.First)]
    public static void Postfix(LocationConditionsPanel __instance, RaidSettings raidSettings)
    {
        try
        {
            var display = __instance.gameObject.GetComponent<FrozenTimeDisplay>();
            if (display == null)
            {
                display = __instance.gameObject.AddComponent<FrozenTimeDisplay>();
            }

            var map = raidSettings?.SelectedLocation?.Id;
            if (map is TransitPatch.DayFactory or TransitPatch.NightFactory && ServerClock.GetMenu() is { FactoryOnlyOneTime: true } saved)
            {
                // Factory keeps its own times, the first one is day and the second one is night
                var night = saved.IsNightFactory(saved.Time);
                display.ShowOnly(__instance, night);
                raidSettings.SelectedDateTime = night ? EDateTime.PAST : EDateTime.CURR;
                return;
            }

            var clock = string.Equals(map, Labyrinth, StringComparison.OrdinalIgnoreCase)
                ? ServerClock.GetMenu()
                : ServerClock.ForMap(map);
            if (clock == null)
            {
                if (display.ShowsSecond && raidSettings != null)
                {
                    // Night was picked by the mod for Factory, it must not carry over to the next map
                    display.ShowOnly(__instance, false);
                    raidSettings.SelectedDateTime = EDateTime.CURR;
                }

                display.Release(__instance);
                return;
            }

            display.Freeze(__instance, clock.Time);
            raidSettings.SelectedDateTime = EDateTime.CURR;
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"Time panel: {e}");
        }
    }
}

/// <summary>Raid loading: create the raid with our time</summary>
public class RaidCreatePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.LocalGameCreate));
    }

    // Before Fika, which replaces the game's own code here and needs our time already set
    [PatchPrefix]
    [HarmonyPriority(Priority.First)]
    public static void Prefix(TarkovApplication __instance)
    {
        try
        {
            var raidSettings = __instance._raidSettings;

            // The menu uses the second time for night Factory, a transit has to do the same
            if (raidSettings?.SelectedLocation?.Id == TransitPatch.NightFactory)
            {
                raidSettings.SelectedDateTime = EDateTime.PAST;
                return;
            }

            var clock = ServerClock.ForRaid(raidSettings?.SelectedLocation?.Id);
            if (clock == null)
            {
                return;
            }

            raidSettings.SelectedDateTime = EDateTime.CURR;
            clock.ApplyTo(__instance._localGameDateTime);
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"Raid loading: {e}");
        }
    }
}

/// <summary>Raid start: the time spent on loading does not count</summary>
public class RaidStartPatch : ModulePatch
{
    /// <summary>The clock of the raid that is running, null on a map the mod leaves alone</summary>
    internal static ServerClock Current { get; private set; }

    protected override MethodBase GetTargetMethod()
    {
        return AccessTools.Method(typeof(GameWorld), nameof(GameWorld.OnGameStarted));
    }

    [PatchPostfix]
    public static void Postfix(GameWorld __instance)
    {
        try
        {
            Current = null;
            var isFollowed = ServerClock.IsFollowed(__instance.LocationId);
            if (!isFollowed && !FikaSupport.IsOn)
            {
                return;
            }

            // With Fika the server also has to know about raids on the other maps, to see how long they last
            var clock = ServerClock.StartRaid();
            if (clock == null || !isFollowed)
            {
                return;
            }

            Current = clock;
            clock.ApplyTo(__instance.GameDateTime);
            __instance.gameObject.AddComponent<RaidSpeedCheck>().Begin(clock);
            Plugin.LogSource.LogInfo($"Raid started at {clock.Time:HH:mm:ss}, clock speed {clock.RaidSpeed}x");
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"Raid start: {e}");
        }
    }
}

/// <summary>Transit to Factory: every transit leads to the day version, at night it is changed to the night version</summary>
public class TransitPatch : ModulePatch
{
    internal const string DayFactory = "factory4_day";
    internal const string NightFactory = "factory4_night";

    protected override MethodBase GetTargetMethod()
    {
        for (var type = typeof(LocalTransitController); type != null; type = type.BaseType)
        {
            var method = AccessTools
                .GetDeclaredMethods(type)
                .FirstOrDefault(m => m.Name == "Transit" && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(TransitPoint));
            if (method != null)
            {
                return method;
            }
        }

        return null;
    }

    /// <param name="__0">The transit point the player used</param>
    [PatchPrefix]
    public static void Prefix(TransitPoint __0)
    {
        try
        {
            if (__0.parameters.location != DayFactory)
            {
                return;
            }

            // On a map with its own fixed time, such as The Labyrinth, the saved time counts
            var running = RaidStartPatch.Current;
            var clock = running ?? ServerClock.GetMenu();
            if (clock == null)
            {
                return;
            }

            var time = running == null ? clock.Time : Singleton<GameWorld>.Instance.GameDateTime.Calculate().ToManaged();
            if (clock.IsNightFactory(time))
            {
                __0.parameters.location = NightFactory;
            }

            Plugin.LogSource.LogInfo($"Transit at {time:HH:mm:ss} goes to {__0.parameters.location}");
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"Transit: {e}");
        }
    }
}
