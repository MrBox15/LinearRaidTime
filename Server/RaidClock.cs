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

    /// <summary>Like the one for Fika, but for solo play. At 0 every raid adds the hours.</summary>
    [JsonPropertyName("soloMinimumRaidMinutes")]
    public double SoloMinimumRaidMinutes { get; set; } = 0;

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

    /// <summary>Only used when Fika is installed</summary>
    [JsonPropertyName("fika")]
    public FikaConfig Fika { get; set; } = new();

    /// <summary>Everything in the file that is not one of the settings above, usually a misspelled name</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

public record FikaConfig
{
    /// <summary>How long a raid has to last, in real minutes, before the hours after a raid are added</summary>
    [JsonPropertyName("minimumRaidMinutes")]
    public double MinimumRaidMinutes { get; set; } = 10;

    [JsonPropertyName("ignoreScavRaids")]
    public bool IgnoreScavRaids { get; set; } = true;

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
    private const double MaxRaidSpeed = 100;
    private const double MaxHoursAdded = 100;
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

    // Only for the minimum length of a solo raid, all maps of a transit count as one raid
    private double _secondsOnOtherMaps;
    private bool _isInTransit;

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

        var unknown = _config.Unknown?.Keys.ToList() ?? [];
        unknown.AddRange(_config.Fika.Unknown?.Keys.Select(name => $"fika.{name}") ?? []);
        foreach (var name in unknown)
        {
            logger.Warning($"Linear Raid Time: \"{name}\" in config.json is not a setting of this mod, check the spelling");
        }

        var defaults = new ClockConfig();

        // A clock that stands still or runs back was never tried in the game, and a huge number overflows the date
        if (_config.RaidSpeed is <= 0 or > MaxRaidSpeed)
        {
            logger.Warning($"Linear Raid Time: raidSpeed has to be above 0 and at most {MaxRaidSpeed}, using {defaults.RaidSpeed}");
            _config.RaidSpeed = defaults.RaidSpeed;
        }

        // Below 0 turns the clock back, and a huge number overflows the date
        if (_config.HoursAddedAfterRaid is < 0 or > MaxHoursAdded)
        {
            logger.Warning($"Linear Raid Time: hoursAddedAfterRaid has to be from 0 to {MaxHoursAdded}, using {defaults.HoursAddedAfterRaid}");
            _config.HoursAddedAfterRaid = defaults.HoursAddedAfterRaid;
        }

        _config.SoloMinimumRaidMinutes = ReadMinutes(
            "soloMinimumRaidMinutes",
            _config.SoloMinimumRaidMinutes,
            defaults.SoloMinimumRaidMinutes
        );
        _config.Fika.MinimumRaidMinutes = ReadMinutes(
            "minimumRaidMinutes",
            _config.Fika.MinimumRaidMinutes,
            defaults.Fika.MinimumRaidMinutes
        );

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
            return StateAt(_time);
        }
    }

    /// <summary>A map is being loaded. Without a transit before it this is a new raid, also when the last one crashed.</summary>
    public void BeginMap()
    {
        lock (_lock)
        {
            if (!_isInTransit)
            {
                _secondsOnOtherMaps = 0;
            }

            _isInTransit = false;
        }
    }

    public ClockState StartRaid()
    {
        lock (_lock)
        {
            _raidStarted = Now();
            return StateAt(_time);
        }
    }

    public void EndRaid(EndLocalRaidRequestData request)
    {
        lock (_lock)
        {
            var measuredSeconds = _raidStarted is null ? 0 : Now() - _raidStarted.Value;
            _raidStarted = null;

            var seconds = request.Results?.PlayTime ?? measuredSeconds;
            var time = _time;
            var map = request.ServerId?.Split('.')[0] ?? string.Empty;

            // Time stands still on maps with their own fixed time, so what is played there does not count
            if (!IsUntouched(map))
            {
                time = time.AddSeconds(seconds * _config.RaidSpeed);
            }

            // A transit continues on the next map, the raid is not over yet
            if (request.Results?.Result == ExitStatus.TRANSIT)
            {
                _secondsOnOtherMaps += seconds;
                _isInTransit = true;
            }
            else if (_secondsOnOtherMaps + seconds >= _config.SoloMinimumRaidMinutes * 60)
            {
                time = time.AddHours(_config.HoursAddedAfterRaid);
            }

            ChangeTime(time, map);
        }
    }

    private void ChangeTime(DateTime time, string map)
    {
        var before = TimeText;
        _time = time;
        SaveTime();

        if (_config.Debug)
        {
            logger.Info($"Linear Raid Time: left {map}, the time went from {before} to {TimeText}");
        }
    }

    // The rest of this part is for the group rules, see FikaRaids

    public double RaidSpeed => _config.RaidSpeed;
    public double HoursAddedAfterRaid => _config.HoursAddedAfterRaid;
    public FikaConfig FikaSettings => _config.Fika;

    public DateTime SavedTime
    {
        get
        {
            lock (_lock)
            {
                return _time;
            }
        }
    }

    public ClockState GetSavedState()
    {
        return StateAt(SavedTime);
    }

    /// <summary>Maps with their own fixed time, time stands still there</summary>
    public bool IsUntouched(string map)
    {
        return _config.UntouchedMaps.Contains(map, StringComparer.OrdinalIgnoreCase);
    }

    public bool IsNightFactory(DateTime time)
    {
        // The night normally runs past midnight, 21:30 to 06:00
        return _nightFactoryFrom > _nightFactoryUntil
            ? time.TimeOfDay >= _nightFactoryFrom || time.TimeOfDay < _nightFactoryUntil
            : time.TimeOfDay >= _nightFactoryFrom && time.TimeOfDay < _nightFactoryUntil;
    }

    /// <summary>Move the clock to the time of a raid that ended. It never goes back.</summary>
    public void MoveTo(DateTime time, string map)
    {
        lock (_lock)
        {
            ChangeTime(time > _time ? time : _time, map);
        }
    }

    public ClockState StateAt(DateTime time)
    {
        return new ClockState
        {
            Ticks = time.Ticks,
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
        if (AddMissing(file, defaults))
        {
            WriteConfig(file.ToJsonString(Indented));
        }
    }

    private static bool AddMissing(JsonObject file, JsonObject defaults)
    {
        var changed = false;
        foreach (var (name, value) in defaults)
        {
            if (!file.ContainsKey(name))
            {
                file[name] = value?.DeepClone();
                changed = true;
            }
            else if (value is JsonObject section && file[name] is JsonObject fileSection)
            {
                changed |= AddMissing(fileSection, section);
            }
        }

        return changed;
    }

    private double ReadMinutes(string setting, double minutes, double defaultMinutes)
    {
        if (minutes >= 0)
        {
            return minutes;
        }

        logger.Warning($"Linear Raid Time: {setting} can't be below 0, using {defaultMinutes}");
        return defaultMinutes;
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

    public static long Now()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }
}
