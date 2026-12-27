using System.Reflection;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.InRaid;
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

/// <summary>The forecast is made ahead of time, so its in-raid times have to follow the clock when it is sent</summary>
public class CurrentWeatherPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(WeatherController).GetMethod(nameof(WeatherController.Generate));
    }

    [PatchPostfix]
    public static void Postfix(WeatherData __result)
    {
        Retime(__result.Weather);
    }

    internal static void Retime(Weather? weather)
    {
        if (weather?.Timestamp is not { } timestamp)
        {
            return;
        }

        var time = LinearRaidTimeMod.Clock.GetTime(timestamp);
        weather.Time = $"{time.FormatToBsgDate()} {time.GetBsgFormattedWeatherTime()}";
    }
}

public class RaidWeatherPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(WeatherController).GetMethod(nameof(WeatherController.GenerateLocal));
    }

    [PatchPostfix]
    public static void Postfix(GetLocalWeatherResponseData __result)
    {
        foreach (var weather in __result.Weather ?? [])
        {
            CurrentWeatherPatch.Retime(weather);
        }
    }
}

public class RaidEndPatch : AbstractPatch
{
    protected override MethodBase? GetTargetMethod()
    {
        return typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.EndLocalRaidAsync));
    }

    [PatchPrefix]
    public static void Prefix(EndLocalRaidRequestData request)
    {
        try
        {
            LinearRaidTimeMod.Clock.EndRaid(request);
        }
        catch (Exception e)
        {
            // Never get in the way of saving the raid
            LinearRaidTimeMod.Logger.Error($"Linear Raid Time: could not update the clock, {e.Message}");
        }
    }
}
