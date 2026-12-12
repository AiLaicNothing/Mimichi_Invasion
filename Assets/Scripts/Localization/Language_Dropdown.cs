using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Put this on a TMP_Dropdown (Options panel, pause menu...).
/// It fills itself with English / Español and changes the game language on select.
/// The choice is saved and restored on the next launch.
/// </summary>
[RequireComponent(typeof(TMP_Dropdown))]
public class Language_Dropdown : MonoBehaviour
{
    private TMP_Dropdown dropdown;

    private void Awake()
    {
        dropdown = GetComponent<TMP_Dropdown>();
        dropdown.ClearOptions();
        dropdown.AddOptions(new List<string>(Loc.LanguageNames));
    }

    private void OnEnable()
    {
        Refresh();
        dropdown.onValueChanged.AddListener(OnSelected);
        Loc.Changed += Refresh;
    }

    private void OnDisable()
    {
        dropdown.onValueChanged.RemoveListener(OnSelected);
        Loc.Changed -= Refresh;
    }

    private void Refresh()
    {
        int index = System.Array.IndexOf(Loc.LanguageCodes, Loc.CurrentCode);
        if (index < 0) index = 0;
        dropdown.SetValueWithoutNotify(index);
        dropdown.RefreshShownValue();
    }

    private void OnSelected(int index)
    {
        if (index < 0 || index >= Loc.LanguageCodes.Length) return;
        Loc.SetLanguage(Loc.LanguageCodes[index]);
    }
}
