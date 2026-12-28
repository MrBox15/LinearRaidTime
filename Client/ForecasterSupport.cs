using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using SPTushonka.Reflection.Il2Cpp;
using SPTushonka.Reflection.Patching;

namespace LinearRaidTime.Client;

/// <summary>
///     Only does something when Forecaster is installed, which is found by name like Fika.
///     Forecaster works out its weather from a clock of its own that always runs at 7x. It gets ours instead,
///     so the forecast is for the time in the menu, and the raid gets the weather that the forecast showed.
/// </summary>
internal static class ForecasterSupport
{
    internal const string Forecaster = "com.mybutthasarash.forecaster";

    // Forecaster counts at 7x since 1970, so its weather only changes on dates far from now. 120000 days moves our date there.
    private const double SecondsAhead = 120000d * 24 * 60 * 60;

    private static bool _hasWarned;

    public static bool IsOn { get; } = Plugin.IsInstalled(Forecaster);

    /// <summary>The time in Forecaster's own unit, null when the mod has to leave it alone</summary>
    public static double? GetSeconds()
    {
        try
        {
            return GetTime() is { } time ? (time - DateTime.UnixEpoch).TotalSeconds + SecondsAhead : null;
        }
        catch (Exception e)
        {
            // Once is enough, the radar can ask for the time every frame
            if (!_hasWarned)
            {
                _hasWarned = true;
                Plugin.LogSource.LogError($"Forecaster time: {e}");
            }

            return null;
        }
    }

    private static DateTime? GetTime()
    {
        // The menu can have the hideout loaded behind it
        var world = Singleton<GameWorld>.Instance;
        if (world == null || world.TryCast<HideoutGameWorld>() != null)
        {
            return ServerClock.Latest?.Time;
        }

        // The raid's own clock, so everyone in a group gets the same weather, also after a transit or when joining late
        return ServerClock.IsFollowed(world.LocationId) && world.GameDateTime is { } raidTime ? raidTime.Calculate().ToManaged() : null;
    }
}

/// <summary>What time it is for Forecaster</summary>
public class ForecasterTimePatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return Plugin.FindMethod(ForecasterSupport.Forecaster, "Forecaster.Schedule", "get_TarkovNow");
    }

    [PatchPostfix]
    public static void Postfix(ref double __result)
    {
        __result = ForecasterSupport.GetSeconds() ?? __result;
    }
}

/// <summary>How fast time runs for Forecaster, for the minutes in the forecast and the radar</summary>
public class ForecasterSpeedPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return Plugin.FindMethod(ForecasterSupport.Forecaster, "Forecaster.Schedule", "get_Acceleration");
    }

    [PatchPostfix]
    public static void Postfix(ref double __result)
    {
        __result = ServerClock.Latest?.RaidSpeed ?? __result;
    }
}

/// <summary>
///     Forecaster remembers the time at which the map was confirmed, because its clock runs on while the raid loads.
///     Ours stands still, and for someone who joins late the remembered time would be the wrong one.
/// </summary>
public class ForecasterLockPatch : ModulePatch
{
    protected override MethodBase GetTargetMethod()
    {
        return Plugin.FindMethod(ForecasterSupport.Forecaster, "Forecaster.WeatherLock", "TryGet");
    }

    [PatchPostfix]
    public static void Postfix(ref bool __result)
    {
        __result = __result && ForecasterSupport.GetSeconds() == null;
    }
}
