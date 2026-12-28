using System;
using System.Globalization;
using System.Reflection;
using EFT.UI;
using EFT.UI.Matchmaker;
using TMPro;
using UnityEngine;

namespace LinearRaidTime.Client;

/// <summary>Sits on the time panel and decides which of the game's two times is visible, and what it says</summary>
public class FrozenTimeDisplay : MonoBehaviour
{
    // The menu clock changes several times per second, so a text that stays this long is not written by the game anymore
    private const long SettledAfterMs = 2000;

    // Looked up by name, so a rename in a game update only costs this text and not the whole mod
    private static readonly PropertyInfo FirstTimeProperty = typeof(LocationConditionsPanel).GetProperty("_currentPhaseTime");

    private TextMeshProUGUI _label;
    private GameObject _hiddenTime;
    private GameObject _hiddenToggle;
    private GameObject _otherToggle;
    private string _text;
    private long _lastWritten;

    public FrozenTimeDisplay(IntPtr pointer)
        : base(pointer) { }

    /// <summary>True while the first time is hidden instead of the second one, for night Factory</summary>
    public bool ShowsSecond { get; private set; }

    /// <summary>One time that stands still</summary>
    public void Freeze(LocationConditionsPanel panel, DateTime time)
    {
        ShowOnly(panel, false);

        _label = FirstTime(panel);
        if (_label == null)
        {
            Plugin.LogSource.LogWarning("The time text was not found, the menu clock will look like it is moving");
            return;
        }

        // The game makes a new text every frame, there is no need for that while the time stands still.
        // Forecaster updates itself together with the panel, so with that mod it has to stay on.
        panel.enabled = ForecasterSupport.IsOn;

        _text = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        _label.text = _text;
    }

    /// <summary>Select one of the game's two times and hide the other one</summary>
    public void ShowOnly(LocationConditionsPanel panel, bool second)
    {
        var hasChoice = panel._amTimeToggle != null && panel._pmTimeToggle != null;
        if (second != ShowsSecond || (second && !hasChoice))
        {
            Release(panel);
        }

        StopFreezing(panel);

        // The screens after the map selection have one time without a choice, the game already shows the right one there
        if (second && !hasChoice)
        {
            return;
        }

        ShowsSecond = second;

        var selected = second ? panel._pmTimeToggle : panel._amTimeToggle;
        if (selected != null)
        {
            selected.isOn = true;
        }

        Component otherTime = second ? FirstTime(panel) : panel._nextPhaseTime;
        Component otherToggle = second ? panel._amTimeToggle : panel._pmTimeToggle;

        // Only remember what was visible, so Release never shows something the game had hidden itself
        if (Hide(otherTime))
        {
            _hiddenTime = otherTime.gameObject;
        }

        if (Hide(otherToggle))
        {
            _hiddenToggle = otherToggle.gameObject;
        }

        _otherToggle = otherToggle == null ? null : otherToggle.gameObject;
        _lastWritten = Environment.TickCount64;
        enabled = true;
    }

    /// <summary>Give the panel back to the game, for maps with their own fixed time</summary>
    public void Release(LocationConditionsPanel panel)
    {
        StopFreezing(panel);
        ShowsSecond = false;

        if (_hiddenTime != null)
        {
            _hiddenTime.SetActive(true);
            _hiddenTime = null;
        }

        if (_hiddenToggle != null)
        {
            _hiddenToggle.SetActive(true);
            _hiddenToggle = null;
        }
    }

    private void StopFreezing(LocationConditionsPanel panel)
    {
        _text = null;
        _otherToggle = null;
        enabled = false;
        panel.enabled = true;
    }

    // Only a safety net, in case something still writes to the text or shows the hidden choice again, as Forecaster does
    // after Icebreaker. Turns itself off when nothing does.
    private void LateUpdate()
    {
        if (_otherToggle != null && _otherToggle.activeSelf)
        {
            _otherToggle.SetActive(false);
            _hiddenToggle = _otherToggle;
        }

        if (_text != null && _label != null && _label.text != _text)
        {
            _label.text = _text;
            _lastWritten = Environment.TickCount64;
        }
        else if (Environment.TickCount64 - _lastWritten > SettledAfterMs)
        {
            enabled = false;
        }
    }

    private void OnDestroy()
    {
        // The loader can keep this class in memory after the menu is gone, so let go of the menu's objects
        _text = null;
        _label = null;
        _hiddenTime = null;
        _hiddenToggle = null;
        _otherToggle = null;
    }

    private static TextMeshProUGUI FirstTime(LocationConditionsPanel panel)
    {
        return FirstTimeProperty?.GetValue(panel) as TextMeshProUGUI;
    }

    /// <returns>True when it was visible before</returns>
    private static bool Hide(Component component)
    {
        if (component == null || !component.gameObject.activeSelf)
        {
            return false;
        }

        component.gameObject.SetActive(false);
        return true;
    }
}
