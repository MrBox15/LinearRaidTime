using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Enums;
using Path = System.IO.Path;

namespace LinearRaidTime.Server;

public record ClockConfig
{
    /// <summary>The current time, saved after each raid</summary>
    [JsonPropertyName("clocktime")]
    public string ClockTime { get; set; } = "08:00:00";

    /// <summary>Show the new time in the server window after each raid</summary>
    [JsonPropertyName("debug")]
    public bool Debug { get; set; } = false;

    [JsonPropertyName("raidSpeed")]
    public double RaidSpeed { get; set; } = 4;

    [JsonPropertyName("hoursAddedAfterRaid")]
    public double HoursAddedAfterRaid { get; set; } = 2;

    [JsonPropertyName("nightFactoryFrom")]
    public string NightFactoryFrom { get; set; } = "21:30";

    [JsonPropertyName("nightFactoryUntil")]
    public string NightFactoryUntil { get; set; } = "06:00";

    /// <summary>Offer only day or night Factory in the menu, depending on the current time</summary>
    [JsonPropertyName("factoryOnlyOneTime")]
    public bool FactoryOnlyOneTime { get; set; } = false;

    [JsonPropertyName("untouchedMaps")]
    public List<string> UntouchedMaps { get; set; } =
    [
        "factory4_day",
        "factory4_night",
        "factory_event",
        "laboratory",
        "laboratory_dark",
        "laboratory_event",
        "labyrinth",
        "icebreaker",
        "terminal",
        "terminal_ui",
        "sandbox_start",
        "hideout",
        "develop",
    ];

    /// <summary>Everything in the file that is not one of the settings above, usually a misspelled name</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>What the client plugin receives</summary>
public record ClockState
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
    public List<string> UntouchedMaps { get; set; } = [];
}

/// <summary>
///     The one clock. It stands still, except while a raid is running.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class RaidClock(ISptLogger<RaidClock> logger)
{
    private const string TimeFormat = "HH:mm:ss";
    private const double DefaultRaidSpeed = 4;
    private const double MaxRaidSpeed = 100;
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // A setting that is in the file twice or is null counts as a typo, it would only fail later when the time is saved
    private static readonly JsonSerializerOptions Strict = new()
    {
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
    };

    private readonly string _configFile = Path.Combine(
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!,
        "config.json"
    );
    private ClockConfig _config = new();
    private readonly Lock _lock = new();

    // Has to be UTC, the server converts any other kind using the PC's time zone
    private DateTime _time;
    private TimeSpan _nightFactoryFrom;
    private TimeSpan _nightFactoryUntil;
    private long? _raidStarted;

    public bool IsDebug => _config.Debug;

    /// <summary>False when the mod failed to load, the game then runs as without it</summary>
    public bool IsReady { get; set; }

    public void Load()
    {
        if (!File.Exists(_configFile))
        {
            WriteConfig(JsonSerializer.Serialize(_config, Indented));
            logger.Info("Linear Raid Time: config.json was missing, made a new one with the default settings");
        }

        var json = File.ReadAllText(_configFile);
        _config = JsonSerializer.Deserialize<ClockConfig>(json, Strict) ?? throw new JsonException();
        AddMissingSettings(json);

        foreach (var name in _config.Unknown?.Keys.ToList() ?? [])
        {
            logger.Warning($"Linear Raid Time: \"{name}\" in config.json is not a setting of this mod, check the spelling");
        }

        // A clock that stands still or runs back was never tried in the game, and a huge number overflows the date
        if (_config.RaidSpeed is <= 0 or > MaxRaidSpeed)
        {
            logger.Warning($"Linear Raid Time: raidSpeed has to be above 0 and at most {MaxRaidSpeed}, using {DefaultRaidSpeed}");
            _config.RaidSpeed = DefaultRaidSpeed;
        }

        var defaults = new ClockConfig();
        _nightFactoryFrom = ReadTime("nightFactoryFrom", _config.NightFactoryFrom, defaults.NightFactoryFrom);
        _nightFactoryUntil = ReadTime("nightFactoryUntil", _config.NightFactoryUntil, defaults.NightFactoryUntil);
        _time = DateTime.UtcNow.Date + ReadTime("clocktime", _config.ClockTime, defaults.ClockTime);
    }

    public string TimeText => _time.ToString(TimeFormat, CultureInfo.InvariantCulture);

    /// <summary>In-raid time at a real timestamp. "Now" is always the frozen time while no raid is running.</summary>
    public DateTime GetTime(long timestamp)
    {
        lock (_lock)
        {
            var secondsPassed = timestamp - (_raidStarted ?? Now());
            return _time.AddSeconds(secondsPassed * _config.RaidSpeed);
        }
    }

    /// <summary>Called by the menu and while a raid loads, so no raid is running</summary>
    public ClockState GetMenuState()
    {
        lock (_lock)
        {
            // Also clears a raid that never ended, for example after a game crash
            _raidStarted = null;
            return State();
        }
    }

    public ClockState StartRaid()
    {
        lock (_lock)
        {
            _raidStarted = Now();
            return State();
        }
    }

    public void EndRaid(EndLocalRaidRequestData request)
    {
        lock (_lock)
        {
            var measuredSeconds = _raidStarted is null ? 0 : Now() - _raidStarted.Value;
            _raidStarted = null;

            var before = TimeText;
            var map = request.ServerId?.Split('.')[0] ?? string.Empty;

            // Time stands still on maps with their own fixed time, so what is played there does not count
            if (!_config.UntouchedMaps.Contains(map, StringComparer.OrdinalIgnoreCase))
            {
                _time = _time.AddSeconds((request.Results?.PlayTime ?? measuredSeconds) * _config.RaidSpeed);
            }

            // A transit continues on the next map, the raid is not over yet
            if (request.Results?.Result != ExitStatus.TRANSIT)
            {
                _time = _time.AddHours(_config.HoursAddedAfterRaid);
            }

            SaveTime();

            if (_config.Debug)
            {
                logger.Info($"Linear Raid Time: left {map}, the time went from {before} to {TimeText}");
            }
        }
    }

    private ClockState State()
    {
        return new ClockState
        {
            Ticks = _time.Ticks,
            RaidSpeed = _config.RaidSpeed,
            NightFactoryFrom = _nightFactoryFrom.TotalSeconds,
            NightFactoryUntil = _nightFactoryUntil.TotalSeconds,
            FactoryOnlyOneTime = _config.FactoryOnlyOneTime,
            UntouchedMaps = _config.UntouchedMaps,
        };
    }

    /// <summary>A config from an older version of the mod gets the new settings, the rest of the file stays as it is</summary>
    private void AddMissingSettings(string json)
    {
        var file = JsonNode.Parse(json)!.AsObject();
        var defaults = JsonSerializer.SerializeToNode(new ClockConfig())!.AsObject();
        var missing = defaults.Where(setting => !file.ContainsKey(setting.Key)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        foreach (var setting in missing)
        {
            file[setting.Key] = setting.Value?.DeepClone();
        }

        WriteConfig(file.ToJsonString(Indented));
    }

    private TimeSpan ReadTime(string setting, string text, string defaultText)
    {
        if (TryReadTime(text, out var time))
        {
            return time.ToTimeSpan();
        }

        logger.Warning($"Linear Raid Time: {setting} \"{text}\" is not a time like {defaultText}, using {defaultText}");
        TryReadTime(defaultText, out time);
        return time.ToTimeSpan();
    }

    private static bool TryReadTime(string text, out TimeOnly time)
    {
        // A single H also accepts two digits
        return TimeOnly.TryParseExact(text, ["H:mm:ss", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }

    private void SaveTime()
    {
        _config.ClockTime = TimeText;
        if (!File.Exists(_configFile))
        {
            WriteConfig(JsonSerializer.Serialize(_config, Indented));
            return;
        }

        // Change only clocktime, every other setting in the file stays as the player wrote it
        var config = JsonNode.Parse(File.ReadAllText(_configFile))!;
        config["clocktime"] = TimeText;
        WriteConfig(config.ToJsonString(Indented));
    }

    private void WriteConfig(string json)
    {
        // Written next to it first, so a crash while saving can't leave a broken config
        var newFile = _configFile + ".new";
        File.WriteAllText(newFile, json);
        File.Move(newFile, _configFile, true);
    }

    private static long Now()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
