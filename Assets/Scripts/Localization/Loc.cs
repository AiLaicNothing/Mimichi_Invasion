using System;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;
using UnityEngine.ResourceManagement.AsyncOperations;

/// <summary>
/// Small wrapper around Unity Localization for texts set from code.
///
///   Loc.Get("common.loading", "Loading...")
///   Loc.Format("wave.normal", "WAVE {0}", wave)
///
/// The second argument is the English fallback, used while the table loads
/// or if the key is missing, so nothing ever shows up empty.
/// Static scene labels don't need this: they use a LocalizeStringEvent component
/// (Tools > Mimichi > Localization > Localize texts in all scenes adds them).
/// </summary>
public static class Loc
{
    public const string TableName = "UI";
    public const string PrefsKey = "settings_language";

    /// <summary>Locale codes the game supports, in dropdown order.</summary>
    public static readonly string[] LanguageCodes = { "en", "es" };

    /// <summary>Names shown in the language dropdown (always in their own language).</summary>
    public static readonly string[] LanguageNames = { "English", "Español" };

    /// <summary>Fired when the language changes and its table is loaded.</summary>
    public static event Action Changed;

    private static StringTable table;

    public static bool IsReady => table != null;

    /// <summary>Code of the selected language ("en", "es"), or "en" before init.</summary>
    public static string CurrentCode
    {
        get
        {
            if (table != null) return table.LocaleIdentifier.Code;
            return PlayerPrefs.GetString(PrefsKey, LanguageCodes[0]);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        // Reset statics (works with "Enter Play Mode Options" / no domain reload).
        table = null;
        Changed = null;

        if (!LocalizationSettings.HasSettings)
        {
            Debug.LogWarning("Loc: no Localization Settings found. Run Tools > Mimichi > Localization > 1. Create languages and tables.");
            return;
        }

        LocalizationSettings.SelectedLocaleChanged -= HandleLocaleChanged;
        LocalizationSettings.SelectedLocaleChanged += HandleLocaleChanged;
        LocalizationSettings.InitializationOperation.Completed += _ => LoadTable();
    }

    private static void HandleLocaleChanged(Locale locale) => LoadTable();

    private static void LoadTable()
    {
        AsyncOperationHandle<StringTable> op = LocalizationSettings.StringDatabase.GetTableAsync(TableName);
        op.Completed += handle =>
        {
            if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
            {
                Debug.LogWarning($"Loc: could not load the '{TableName}' string table.");
                return;
            }

            // Ignore a late answer for a language that is no longer selected.
            AsyncOperationHandle<Locale> selected = LocalizationSettings.SelectedLocaleAsync;
            if (selected.IsDone && selected.Result != null && handle.Result.LocaleIdentifier.Code != selected.Result.Identifier.Code)
                return;

            table = handle.Result;
            Changed?.Invoke();
        };
    }

    /// <summary>Translated text for <paramref name="key"/>, or <paramref name="fallback"/>.</summary>
    public static string Get(string key, string fallback)
    {
        if (table != null)
        {
            StringTableEntry entry = table.GetEntry(key);
            if (entry != null && !string.IsNullOrEmpty(entry.Value)) return entry.Value;
        }

        return fallback;
    }

    /// <summary>Like <see cref="Get"/> but runs string.Format with <paramref name="args"/> ({0}, {1}...).</summary>
    public static string Format(string key, string fallback, params object[] args)
    {
        string format = Get(key, fallback);
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            Debug.LogWarning($"Loc: bad format in key '{key}' for language '{CurrentCode}'.");
            try { return string.Format(fallback, args); }
            catch (FormatException) { return fallback; }
        }
    }

    /// <summary>Changes the game language and remembers it.</summary>
    public static void SetLanguage(string code)
    {
        PlayerPrefs.SetString(PrefsKey, code);
        PlayerPrefs.Save();

        if (!LocalizationSettings.HasSettings) return;

        // Wait for init so this also works if called very early.
        LocalizationSettings.InitializationOperation.Completed += _ =>
        {
            Locale locale = LocalizationSettings.AvailableLocales.GetLocale(new LocaleIdentifier(code));
            if (locale == null)
            {
                Debug.LogWarning($"Loc: language '{code}' is not set up.");
                return;
            }

            if (LocalizationSettings.SelectedLocale != locale)
                LocalizationSettings.SelectedLocale = locale;
        };
    }
}
