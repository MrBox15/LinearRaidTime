using System;
using System.Globalization;
using EFT.UI;
using EFT.UI.Matchmaker;
using TMPro;
using UnityEngine;

namespace LinearRaidTime.Client;

/// <summary>Sits on the time panel. The game keeps updating its text, so ours is written after it every frame.</summary>
public class FrozenTimeDisplay : MonoBehaviour
{
    private TextMeshProUGUI _label;
    private GameObject _hiddenTime;
    private GameObject _hiddenToggle;
    private string _text;

    public FrozenTimeDisplay(IntPtr pointer)
        : base(pointer) { }

    /// <summary>True while the first time is hidden instead of the second one, for night Factory</summary>
    public bool ShowsSecond { get; private set; }

    /// <summary>One time that stands still</summary>
    public void Freeze(LocationConditionsPanel panel, DateTime time)
    {
        ShowOnly(panel, false);

        _text = time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        _label = FirstTime(panel);
        if (_label == null)
        {
            Plugin.LogSource.LogWarning("The time text was not found, the menu clock will look like it is moving");
        }
    }

    /// <summary>Select one of the game's two times and hide the other one</summary>
    public void ShowOnly(LocationConditionsPanel panel, bool second)
    {
        if (second != ShowsSecond)
        {
            Release();
            ShowsSecond = second;
        }

        _text = null;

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
    }

    /// <summary>Give the panel back to the game, for maps with their own fixed time</summary>
    public void Release()
    {
        _text = null;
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

    private void OnDestroy()
    {
        // The loader can keep this class in memory after the menu is gone, so let go of the menu's objects
        _text = null;
        _label = null;
        _hiddenTime = null;
        _hiddenToggle = null;
    }

    // Looked up by name, so a rename in a game update only costs this text and not the whole mod
    private static TextMeshProUGUI FirstTime(LocationConditionsPanel panel)
    {
        return typeof(LocationConditionsPanel).GetProperty("_currentPhaseTime")?.GetValue(panel) as TextMeshProUGUI;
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

    private void LateUpdate()
    {
        if (_text != null && _label != null)
        {
            _label.text = _text;
        }
    }
}
