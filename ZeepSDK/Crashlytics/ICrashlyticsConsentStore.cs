namespace ZeepSDK.Crashlytics;

/// <summary>
/// Persisted consent state read and written by <see cref="CrashlyticsConsentPolicy"/>.
/// </summary>
internal interface ICrashlyticsConsentStore
{
    /// <summary>
    /// The user-facing "Crashlytics Enabled" setting. Writing it may raise a change notification
    /// that is routed back into <see cref="CrashlyticsConsentPolicy.OnSettingChanged"/>.
    /// </summary>
    bool ConsentSetting { get; set; }

    /// <summary>
    /// Whether the user has explicitly opted in, either through the dialog or by enabling the setting.
    /// Guards against legacy setting values that were enabled by default.
    /// </summary>
    bool ExplicitConsent { get; set; }

    /// <summary>
    /// Whether the user has answered the consent dialog.
    /// </summary>
    bool NoticeSeen { get; set; }

    /// <summary>
    /// Flushes <see cref="ExplicitConsent"/> and <see cref="NoticeSeen"/> to durable storage.
    /// </summary>
    void Save();
}
