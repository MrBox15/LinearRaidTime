using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Enums;

namespace LinearRaidTime.Server;

/// <summary>
///     The group rules, only used when Fika is installed. Keeps one note for each running raid, so raids can't mix.
///     Fika is found by name: the mod builds, loads and works without any of its files.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class FikaRaids(ISptLogger<FikaRaids> logger, RaidClock clock, IServiceProvider services)
{
    private const string MatchServiceName = "FikaServer.Services.MatchService";

    private readonly Lock _lock = new();

    /// <summary>By Fika's id of the raid, which is the profile id of its host. Only in memory, so a restarted server has none.</summary>
    private readonly Dictionary<MongoId, RaidNote> _raids = [];
    private readonly HashSet<MongoId> _warnedAbout = [];

    /// <summary>How often a raid added its hours. A raid that started before the last time does not move the clock anymore.</summary>
    private int _jumps;

    private Type _matchServiceType = default!;
    private MethodInfo _getMatchId = default!;
    private MethodInfo _getMatch = default!;
    private MethodInfo _getPlayer = default!;
    private PropertyInfo _isHeadless = default!;
    private PropertyInfo _isSpectator = default!;
    private object? _matchService;

    /// <summary>Fika's own list of raids, not ready yet when the mods load</summary>
    private object MatchService =>
        _matchService ??= services.GetService(_matchServiceType) ?? throw new InvalidOperationException("Fika's list of raids was not found");

    /// <summary>False without Fika, the clock then follows the solo rules</summary>
    public bool IsOn { get; set; }

    /// <summary>Fika's own method that closes a raid, for the patch</summary>
    internal static MethodInfo DeleteMatch { get; private set; } = default!;

    /// <returns>False when Fika is not installed</returns>
    public bool Find()
    {
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(MatchServiceName, false)).FirstOrDefault(t => t != null);
        if (type == null)
        {
            return false;
        }

        // Everything is looked up now, so a Fika update that renames something shows at the start and not in a raid
        _matchServiceType = type;
        _getMatchId = Method("GetMatchIdByProfile", typeof(MongoId));
        _getMatch = Method("GetMatch", typeof(MongoId?));
        _getPlayer = Method("GetPlayerInMatch", typeof(MongoId), typeof(MongoId));
        DeleteMatch = Method("DeleteMatch", typeof(MongoId));
        _isHeadless = Property(_getMatch.ReturnType, "IsHeadless");
        _isSpectator = Property(_getPlayer.ReturnType, "IsSpectator");
        return true;
    }

    /// <summary>A player loads a map. The host does it first, the friends wait for it.</summary>
    public void BeginMap(MongoId sessionId, StartLocalRaidRequestData request)
    {
        lock (_lock)
        {
            if (FindMatchId(sessionId) is not { } matchId || matchId != sessionId)
            {
                return;
            }

            var now = RaidClock.Now();
            if (!_raids.TryGetValue(sessionId, out var raid))
            {
                raid = new RaidNote { Time = clock.SavedTime, JumpsAtStart = _jumps };
                _raids[sessionId] = raid;
            }
            else if (raid.Started != null)
            {
                LeaveMap(raid, now);
            }

            raid.Map = request.Location ?? string.Empty;
            raid.Started = now;
            raid.IsRunning = false;
            raid.NightFactory = null;
        }
    }

    /// <summary>The time for a player who is loading a raid: the raid's own time when it is already running or came from a transit</summary>
    public ClockState GetLoadState(MongoId sessionId)
    {
        lock (_lock)
        {
            return FindRaid(sessionId) is { } raid ? clock.StateAt(CurrentTime(raid, RaidClock.Now())) : clock.GetSavedState();
        }
    }

    /// <summary>A player is in the raid. The first one starts its clock, everyone after that gets the time it has by now.</summary>
    public ClockState StartRaid(MongoId sessionId)
    {
        lock (_lock)
        {
            if (FindRaid(sessionId) is not { } raid)
            {
                return clock.GetSavedState();
            }

            raid.Players.Add(sessionId);

            var now = RaidClock.Now();
            // Not between two maps: someone who is still on the last one can't start the next one
            if (!raid.IsRunning && raid.Started != null)
            {
                raid.Started = now;
                raid.IsRunning = true;

                // Another raid can have moved the clock while this one was loading. A transit continues with its own time.
                if (!raid.CameFromTransit)
                {
                    raid.Time = clock.SavedTime;
                    raid.JumpsAtStart = _jumps;
                }
            }

            return clock.StateAt(CurrentTime(raid, now));
        }
    }

    /// <summary>Whether a transit goes to night Factory. The first answer counts for the whole group, so nobody gets split up.</summary>
    public bool IsNightFactory(MongoId sessionId)
    {
        lock (_lock)
        {
            if (FindRaid(sessionId) is not { } raid)
            {
                return clock.IsNightFactory(clock.SavedTime);
            }

            raid.NightFactory ??= clock.IsNightFactory(CurrentTime(raid, RaidClock.Now()));
            return raid.NightFactory.Value;
        }
    }

    /// <summary>Turns real timestamps into the time of this player's raid, for its weather</summary>
    public Func<long, DateTime> GetForecastTimes(MongoId sessionId)
    {
        lock (_lock)
        {
            if (FindRaid(sessionId) is not { } raid)
            {
                return clock.GetTime;
            }

            var time = raid.Time;
            var start = raid is { IsRunning: true, Started: { } started } ? started : RaidClock.Now();
            return timestamp => time.AddSeconds((timestamp - start) * clock.RaidSpeed);
        }
    }

    /// <summary>A player is back in the menu, or goes on to the next map</summary>
    public void LeaveRaid(MongoId sessionId, EndLocalRaidRequestData request)
    {
        lock (_lock)
        {
            // The tutorial is not a raid of Fika. A raid without a note was running when the server restarted.
            if (FindMatchId(sessionId) is not { } matchId || !_raids.TryGetValue(matchId, out var raid))
            {
                Debug("a raid that is not known ended, the clock stays the same");
                return;
            }

            var now = RaidClock.Now();
            var isHost = matchId == sessionId;
            var result = request.Results?.Result;
            if (result == ExitStatus.TRANSIT)
            {
                // Friends can go ahead, the raid itself moves on with its host
                if (isHost && raid.Started != null)
                {
                    LeaveMap(raid, now);
                }

                return;
            }

            // Leaving through the menu or losing the connection does not count
            if (
                result is not (ExitStatus.SURVIVED or ExitStatus.KILLED or ExitStatus.RUNNER or ExitStatus.MISSINGINACTION)
                || (isHost && IsHeadless(matchId))
                || IsSpectator(matchId, sessionId)
            )
            {
                return;
            }

            if (!raid.Players.Contains(sessionId) && _warnedAbout.Add(sessionId))
            {
                logger.Warning($"Linear Raid Time: player {sessionId} does not have the BepInEx part of the mod, or an old version of it");
            }

            // Map, side and start time, with a period in between
            var details = (request.ServerId ?? string.Empty).Split('.');
            var isScav = details.Length > 1 && !details[1].StartsWith("pmc", StringComparison.OrdinalIgnoreCase);
            if (isScav && clock.FikaSettings.IgnoreScavRaids)
            {
                Debug("a scav raid ended, the clock stays the same");
                return;
            }

            if (raid.JumpsAtStart != _jumps)
            {
                Debug("a raid ended that started before the clock was moved, the clock stays the same");
                return;
            }

            // Without the game part of the mod nobody said when the raid really started, loading then counts too.
            // A player who reports from the last map does not get the loading of the next one.
            var isOnMap = raid.IsRunning || string.Equals(details[0], raid.Map, StringComparison.OrdinalIgnoreCase);
            var seconds = isOnMap && raid.Started is { } started ? now - started : 0;
            var time = TimeAfter(raid, seconds);

            if (raid.SecondsOnOtherMaps + seconds >= clock.FikaSettings.MinimumRaidMinutes * 60)
            {
                time = time.AddHours(clock.HoursAddedAfterRaid);
                _jumps++;
            }

            clock.MoveTo(time, details[0]);
        }
    }

    /// <summary>Fika closed the raid: everyone is out, it was cancelled or the host is gone</summary>
    public void Forget(MongoId matchId)
    {
        lock (_lock)
        {
            _raids.Remove(matchId);
        }
    }

    private void LeaveMap(RaidNote raid, long now)
    {
        var seconds = now - (raid.Started ?? now);
        raid.SecondsOnOtherMaps += seconds;
        raid.Time = TimeAfter(raid, seconds);
        raid.Started = null;
        raid.IsRunning = false;
        raid.CameFromTransit = true;
    }

    /// <summary>Stands still while the map loads</summary>
    private DateTime CurrentTime(RaidNote raid, long now)
    {
        return raid is { IsRunning: true, Started: { } started } ? TimeAfter(raid, now - started) : raid.Time;
    }

    /// <summary>The raid's time after this many real seconds on its map. Stands still on maps with their own fixed time.</summary>
    private DateTime TimeAfter(RaidNote raid, long seconds)
    {
        return clock.IsUntouched(raid.Map) ? raid.Time : raid.Time.AddSeconds(seconds * clock.RaidSpeed);
    }

    private RaidNote? FindRaid(MongoId sessionId)
    {
        return FindMatchId(sessionId) is { } matchId ? _raids.GetValueOrDefault(matchId) : null;
    }

    private MongoId? FindMatchId(MongoId sessionId)
    {
        return _getMatchId.Invoke(MatchService, [sessionId]) as MongoId?;
    }

    private bool IsHeadless(MongoId matchId)
    {
        return _getMatch.Invoke(MatchService, [matchId]) is { } match && (bool)_isHeadless.GetValue(match)!;
    }

    private bool IsSpectator(MongoId matchId, MongoId sessionId)
    {
        return _getPlayer.Invoke(MatchService, [matchId, sessionId]) is { } player && (bool)_isSpectator.GetValue(player)!;
    }

    private void Debug(string text)
    {
        if (clock.IsDebug)
        {
            logger.Info($"Linear Raid Time: {text}");
        }
    }

    private MethodInfo Method(string name, params Type[] parameters)
    {
        return _matchServiceType.GetMethod(name, parameters) ?? throw new MissingMethodException($"{name} was not found in Fika");
    }

    private static PropertyInfo Property(Type type, string name)
    {
        return type.GetProperty(name) ?? throw new MissingMemberException($"{name} was not found in Fika");
    }

    /// <summary>What has to be known about one running raid</summary>
    private sealed class RaidNote
    {
        /// <summary>The raid's own time when the current map started</summary>
        public DateTime Time { get; set; }

        /// <summary>When the current map started, null between two maps</summary>
        public long? Started { get; set; }

        /// <summary>False while everyone is still loading</summary>
        public bool IsRunning { get; set; }

        public bool CameFromTransit { get; set; }
        public double SecondsOnOtherMaps { get; set; }
        public string Map { get; set; } = string.Empty;
        public int JumpsAtStart { get; set; }
        public bool? NightFactory { get; set; }

        /// <summary>Everyone whose game reported the start, so everyone with the game part of the mod</summary>
        public HashSet<MongoId> Players { get; } = [];
    }
}
