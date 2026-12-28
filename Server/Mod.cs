using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Utils;

namespace LinearRaidTime.Server;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.mrbox15.linearraidtime";
    public string Name { get; init; } = "LinearRaidTime";
    public string Author { get; init; } = "MrBox15";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("1.1.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("5.0.x");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public bool HasPrepatcher { get; init; }
    public string License { get; init; } = "MIT";
}

[Injectable(TypePriority = OnLoadOrder.Preload)]
public class LinearRaidTimeMod(ISptLogger<LinearRaidTimeMod> logger, RaidClock clock, FikaRaids raids) : IOnLoad
{
    internal static ISptLogger<LinearRaidTimeMod> Logger = default!;
    internal static RaidClock Clock = default!;
    internal static FikaRaids Raids = default!;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        Logger = logger;
        Clock = clock;
        Raids = raids;

        AbstractPatch[] patches = [new InRaidTimePatch(), new CurrentWeatherPatch(), new RaidWeatherPatch(), new RaidEndPatch()];
        try
        {
            clock.Load();
            foreach (var patch in patches)
            {
                patch.Enable();
            }

            clock.IsReady = true;
            logger.Success($"Linear Raid Time: mod loaded successfully, the time is {clock.TimeText}");
            TurnOnFika();
        }
        catch (JsonException)
        {
            // The config is read before any patch is enabled, so there is nothing to undo
            logger.Error("Linear Raid Time: mod failed to load, there is probably a typo in config.json");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logger.Error("Linear Raid Time: mod failed to load, config.json could not be opened or created");
        }
        catch (Exception e)
        {
            // Undo what did work, so the server runs as without the mod
            foreach (var patch in patches)
            {
                patch.Disable();
            }

            // SPT blocks the mod on a wrong SPT version before this code runs, so the cause is always something else
            logger.Error($"Linear Raid Time: mod failed to load, {e.Message}", clock.IsDebug ? e : null);
        }

        return Task.CompletedTask;
    }

    /// <summary>Has its own error, so a problem with Fika never takes the rest of the mod down</summary>
    private void TurnOnFika()
    {
        AbstractPatch[] patches = [new FikaMapPatch(), new FikaRaidClosedPatch()];
        try
        {
            if (!raids.Find())
            {
                return;
            }

            foreach (var patch in patches)
            {
                patch.Enable();
            }

            raids.IsOn = true;
            logger.Success("Linear Raid Time: Fika found, using the group rules");
        }
        catch (Exception e)
        {
            foreach (var patch in patches)
            {
                patch.Disable();
            }

            logger.Error($"Linear Raid Time: Fika found, but its group rules don't work and are off, {e.Message}", clock.IsDebug ? e : null);
        }
    }
}

[Injectable]
public class ClockRouter(JsonUtil jsonUtil, HttpResponseUtil httpResponseUtil, RaidClock clock, FikaRaids raids)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<EmptyRequestData>(
                "/linearraidtime/menu",
                (url, info, sessionId, output, cancellationToken) =>
                    Answer(httpResponseUtil, clock, () => raids.IsOn ? clock.GetSavedState() : clock.GetMenuState())
            ),
            new RouteAction<EmptyRequestData>(
                "/linearraidtime/raidstart",
                (url, info, sessionId, output, cancellationToken) =>
                    Answer(httpResponseUtil, clock, () => raids.IsOn ? raids.StartRaid(sessionId) : clock.StartRaid())
            ),
            // The next two are only asked by a game with Fika
            new RouteAction<EmptyRequestData>(
                "/linearraidtime/raidload",
                (url, info, sessionId, output, cancellationToken) =>
                    Answer(httpResponseUtil, clock, () => raids.IsOn ? raids.GetLoadState(sessionId) : clock.GetMenuState())
            ),
            new RouteAction<EmptyRequestData>(
                "/linearraidtime/nightfactory",
                (url, info, sessionId, output, cancellationToken) =>
                    ValueTask.FromResult(
                        clock.IsReady && (raids.IsOn ? raids.IsNightFactory(sessionId) : clock.IsNightFactory(clock.SavedTime)) ? "true" : "false"
                    )
            ),
        ]
    )
{
    /// <summary>"null" when the mod failed to load, the game then leaves the time alone</summary>
    private static ValueTask<string> Answer(HttpResponseUtil httpResponseUtil, RaidClock clock, Func<ClockState> getState)
    {
        return ValueTask.FromResult(clock.IsReady ? httpResponseUtil.NoBody(getState()) : "null");
    }
}
