using System;
using Comfort.Common;
using EFT;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;

namespace LinearRaidTime.Client;

/// <summary>
///     Measures the raid clock against real time, and corrects it when something else changed its speed.
///     Has no field with a game object: the loader can keep this class in memory after the raid, and all it holds with it.
/// </summary>
public class RaidSpeedCheck : MonoBehaviour
{
    private const double SecondsBetweenChecks = 60;

    private double _speed;
    private DateTime _clockStart;
    private DateTime _realStart;
    private DateTime _nextCheck;

    public RaidSpeedCheck(IntPtr pointer)
        : base(pointer) { }

    public void Begin(ServerClock clock)
    {
        _speed = clock.RaidSpeed;
        _clockStart = clock.Time;
        _realStart = DateTime.UtcNow;
        _nextCheck = _realStart.AddSeconds(SecondsBetweenChecks);
    }

    private void Update()
    {
        if (DateTime.UtcNow < _nextCheck)
        {
            return;
        }

        try
        {
            Check();
        }
        catch (Exception e)
        {
            Plugin.LogSource.LogError($"Clock speed check: {e}");
            Destroy(this);
        }
    }

    private void Check()
    {
        var raidTime = Singleton<GameWorld>.Instance.GameDateTime;
        var realMinutes = (DateTime.UtcNow - _realStart).TotalMinutes;
        var clockMinutes = (raidTime.Calculate().ToManaged() - _clockStart).TotalMinutes;
        var message = $"{realMinutes:0.0} real min moved the raid clock {clockMinutes:0.0} min ({clockMinutes / realMinutes:0.0}x)";

        if (Math.Abs(clockMinutes / realMinutes - _speed) < 0.1)
        {
            Plugin.LogSource.LogInfo($"Clock speed is right: {message}");
            Destroy(this);
            return;
        }

        Plugin.LogSource.LogWarning($"Clock speed is wrong, setting it to {_speed}x again: {message}");
        raidTime.TimeFactor = (float)_speed;
        raidTime.Reset(_clockStart.AddMinutes(realMinutes * _speed).ToIl2Cpp());
        _nextCheck = DateTime.UtcNow.AddSeconds(SecondsBetweenChecks);
    }
}
