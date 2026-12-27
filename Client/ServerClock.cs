using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using EFT;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Il2Cpp;

namespace LinearRaidTime.Client;

/// <summary>The clock as the server part of the mod sends it</summary>
public class ServerClock
{
    [JsonPropertyName("ticks")]
    public long Ticks { get; set; }

    [JsonPropertyName("raidSpeed")]
    public double RaidSpeed { get; set; }

    /// <summary>In seconds since midnight, like the next one</summary>
    [JsonPropertyName("nightFactoryFrom")]
    public double NightFactoryFrom { get; set; }

    [JsonPropertyName("nightFactoryUntil")]
    public double NightFactoryUntil { get; set; }

    [JsonPropertyName("factoryOnlyOneTime")]
    public bool FactoryOnlyOneTime { get; set; }

    [JsonPropertyName("untouchedMaps")]
    public string[] UntouchedMaps { get; set; }

    [JsonIgnore]
    public DateTime Time => new DateTime(Ticks);

    // The panel asks several times in a row while it opens, one answer is enough for that
    private const long MenuAnswerLifetimeMs = 500;
    private static ServerClock _menuAnswer;
    private static long _menuAnswerTime;

    /// <summary>The saved clock while no raid is running</summary>
    public static ServerClock GetMenu()
    {
        if (_menuAnswer == null || Environment.TickCount64 - _menuAnswerTime > MenuAnswerLifetimeMs)
        {
            _menuAnswer = Get("menu");
            _menuAnswerTime = Environment.TickCount64;
        }

        return _menuAnswer;
    }

    /// <summary>The clock for this map, null when the mod has to leave the map alone</summary>
    public static ServerClock ForMap(string map)
    {
        if (string.IsNullOrEmpty(map))
        {
            return null;
        }

        var clock = GetMenu();
        return clock == null || clock.IsUntouched(map) ? null : clock;
    }

    /// <summary>Same question at raid start, without asking the server again: the list can't change while it runs</summary>
    public static bool IsFollowed(string map)
    {
        var clock = _menuAnswer ?? GetMenu();
        return !string.IsNullOrEmpty(map) && clock != null && !clock.IsUntouched(map);
    }

    private bool IsUntouched(string map)
    {
        return UntouchedMaps.Contains(map, StringComparer.OrdinalIgnoreCase);
    }

    private static ServerClock Get(string route)
    {
        try
        {
            return JsonSerializer.Deserialize<ServerClock>(RequestHandler.GetJson("/linearraidtime/" + route));
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"No answer from the server part of the mod: {e.GetBaseException().Message}");
            return null;
        }
    }

    /// <summary>Tell the server that the raid clock starts now</summary>
    public static ServerClock StartRaid()
    {
        return Get("raidstart");
    }

    /// <summary>Whether it is night Factory at this time</summary>
    public bool IsNightFactory(DateTime time)
    {
        var seconds = time.TimeOfDay.TotalSeconds;

        // The night normally runs past midnight, 21:30 to 06:00
        return NightFactoryFrom > NightFactoryUntil
            ? seconds >= NightFactoryFrom || seconds < NightFactoryUntil
            : seconds >= NightFactoryFrom && seconds < NightFactoryUntil;
    }

    /// <summary>Set the raid's own clock to this time and speed</summary>
    public void ApplyTo(GameDateTime raidTime)
    {
        if (raidTime == null)
        {
            return;
        }

        raidTime.TimeFactor = (float)RaidSpeed;
        raidTime.Reset(Time.ToIl2Cpp());
    }
}
