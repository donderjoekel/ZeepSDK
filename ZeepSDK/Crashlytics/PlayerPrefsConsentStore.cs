using BepInEx.Configuration;
using UnityEngine;

namespace ZeepSDK.Crashlytics;

/// <summary>
/// Consent store backed by the BepInEx config entry and Unity <see cref="PlayerPrefs"/>.
/// </summary>
internal sealed class PlayerPrefsConsentStore : ICrashlyticsConsentStore
{
    // The "2" suffix was added when the setting's default flipped from true to false (77df37f),
    // so earlier answers do not count as an explicit choice.
    private const string ExplicitConsentKey = "ZeepSDK.HasExplicitCrashlyticsConsent2";
    private const string NoticeSeenKey = "ZeepSDK.HasSeenCrashlyticsNotice2";

    private readonly ConfigEntry<bool> _setting;

    public PlayerPrefsConsentStore(ConfigEntry<bool> setting)
    {
        _setting = setting;
    }

    public bool ConsentSetting
    {
        get => _setting?.Value == true;
        set
        {
            if (_setting != null)
                _setting.Value = value;
        }
    }

    public bool ExplicitConsent
    {
        get => PlayerPrefs.GetInt(ExplicitConsentKey, 0) == 1;
        set => PlayerPrefs.SetInt(ExplicitConsentKey, value ? 1 : 0);
    }

    public bool NoticeSeen
    {
        get => PlayerPrefs.GetInt(NoticeSeenKey, 0) != 0;
        set => PlayerPrefs.SetInt(NoticeSeenKey, value ? 1 : 0);
    }

    public void Save()
    {
        PlayerPrefs.Save();
    }
}
