using System.Reflection;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Weather;
using SPTarkov.Server.Core.Models.Spt.Weather;
using SPTarkov.Server.Core.Services.InRaid;

namespace LinearRaidTime.Server;

/// <summary>Everything on the server that asks for the in-raid time gets our clock (bots' night gear, temperature)</summary>
public class InRaidTimePatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(WeatherHelper).GetMethod(nameof(WeatherHelper.GetInRaidTime), [typeof(long)]);
    }

    [PatchPrefix]
    public static bool Prefix(long timestamp, ref DateTime __result)
    {
        __result = LinearRaidTimeMod.Clock.GetTime(timestamp);
        return false;
    }
}

/// <summary>
///     The forecast is made ahead of time, so its in-raid times have to follow the clock when it is sent.
///     It is one list for the whole server, so every answer gets its own copy: raids can run at different times.
/// </summary>
public class CurrentWeatherPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(WeatherController).GetMethod(nameof(WeatherController.Generate));
    }

    [PatchPostfix]
    public static void Postfix(WeatherData __result)
    {
        if (__result.Weather is { } weather)
        {
            __result.Weather = Retime(weather, LinearRaidTimeMod.Clock.GetTime);
        }
    }

    internal static Weather Retime(Weather weather, Func<long, DateTime> getTime)
    {
        if (weather.Timestamp is not { } timestamp)
        {
            return weather;
        }

        var time = getTime(timestamp);
        return weather with { Time = $"{time.FormatToBsgDate()} {time.GetBsgFormattedWeatherTime()}" };
    }
}

public class RaidWeatherPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(WeatherController).GetMethod(nameof(WeatherController.GenerateLocal));
    }

    [PatchPostfix]
    public static void Postfix(MongoId sessionId, GetLocalWeatherResponseData __result)
    {
        if (__result.Weather is not { } forecast)
        {
            return;
        }

        var getTime = LinearRaidTimeMod.Raids.IsOn
            ? LinearRaidTimeMod.Raids.GetForecastTimes(sessionId)
            : LinearRaidTimeMod.Clock.GetTime;
        __result.Weather = forecast.Select(weather => CurrentWeatherPatch.Retime(weather, getTime)).ToList();
    }
}

public class RaidEndPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.EndLocalRaidAsync));
    }

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, EndLocalRaidRequestData request)
    {
        try
        {
            if (LinearRaidTimeMod.Raids.IsOn)
            {
                LinearRaidTimeMod.Raids.LeaveRaid(sessionId, request);
                return;
            }

            LinearRaidTimeMod.Clock.EndRaid(request);
        }
        catch (Exception e)
        {
            // Never get in the way of saving the raid
            LinearRaidTimeMod.Logger.Error($"Linear Raid Time: could not update the clock, {e.Message}");
        }
    }
}

/// <summary>A map is being loaded, for a new raid or after a transit</summary>
public class MapLoadPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.StartLocalRaidAsync));
    }

    [PatchPrefix]
    public static void Prefix(MongoId sessionId, StartLocalRaidRequestData request)
    {
        try
        {
            if (LinearRaidTimeMod.Raids.IsOn)
            {
                LinearRaidTimeMod.Raids.BeginMap(sessionId, request);
                return;
            }

            LinearRaidTimeMod.Clock.BeginMap();
        }
        catch (Exception e)
        {
            // Never get in the way of loading the raid
            LinearRaidTimeMod.Logger.Error($"Linear Raid Time: could not follow the raid that is loading, {e.Message}");
        }
    }
}

/// <summary>Only with Fika: a raid is over for everyone, however it ended</summary>
public class FikaRaidClosedPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return FikaRaids.DeleteMatch;
    }

    [PatchPrefix]
    public static void Prefix(MongoId __0)
    {
        LinearRaidTimeMod.Raids.Forget(__0);
    }
}
