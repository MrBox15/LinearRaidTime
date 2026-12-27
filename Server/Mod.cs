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
    public SemanticVersioning.Version Version { get; init; } = new("1.0.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("5.0.x");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public bool HasPrepatcher { get; init; }
    public string License { get; init; } = "MIT";
}

[Injectable(TypePriority = OnLoadOrder.Preload)]
public class LinearRaidTimeMod(ISptLogger<LinearRaidTimeMod> logger, RaidClock clock) : IOnLoad
{
    internal static ISptLogger<LinearRaidTimeMod> Logger = default!;
    internal static RaidClock Clock = default!;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        Logger = logger;
        Clock = clock;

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
}

[Injectable]
public class ClockRouter(JsonUtil jsonUtil, HttpResponseUtil httpResponseUtil, RaidClock clock)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<EmptyRequestData>(
                "/linearraidtime/menu",
                async (url, info, sessionId, output, cancellationToken) =>
                    await Task.FromResult(clock.IsReady ? httpResponseUtil.NoBody(clock.GetMenuState()) : "null")
            ),
            new RouteAction<EmptyRequestData>(
                "/linearraidtime/raidstart",
                async (url, info, sessionId, output, cancellationToken) =>
                    await Task.FromResult(clock.IsReady ? httpResponseUtil.NoBody(clock.StartRaid()) : "null")
            ),
        ]
    ) { }
