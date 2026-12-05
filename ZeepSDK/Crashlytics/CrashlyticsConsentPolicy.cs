namespace ZeepSDK.Crashlytics;

/// <summary>
/// Decides whether crash reports may be sent and drives the reporter accordingly.
/// </summary>
/// <remarks>
/// Reports may only be sent after an explicit opt-in: the setting must be enabled <em>and</em> the
/// explicit-consent flag must be set. The flag exists because the setting used to default to enabled;
/// a setting that is enabled without the flag is a legacy value and is reset to disabled once the UI
/// is ready. Each event computes its whole transition here; change notifications caused by the
/// policy's own writes to <see cref="ICrashlyticsConsentStore.ConsentSetting"/> are ignored.
/// </remarks>
internal sealed class CrashlyticsConsentPolicy
{
    private readonly ICrashlyticsConsentStore _store;
    private readonly ICrashReporter _reporter;
    private bool _active = true;
    private bool _uiReady;
    private bool _writingSetting;

    public CrashlyticsConsentPolicy(ICrashlyticsConsentStore store, ICrashReporter reporter)
    {
        _store = store;
        _reporter = reporter;
    }

    /// <summary>
    /// Whether the user has explicitly opted in. Every outgoing report must be vetoed when false.
    /// </summary>
    public bool MaySend => _store.ConsentSetting && _store.ExplicitConsent;

    /// <summary>
    /// Whether a report can be handed to the reporter right now.
    /// </summary>
    public bool CanSend => MaySend && _reporter.IsStarted;

    /// <summary>
    /// Whether the consent dialog still needs to be shown.
    /// </summary>
    public bool IsPromptPending => _active && !_store.NoticeSeen;

    /// <summary>
    /// The game's UI is ready, so the dialog can be shown and the reporter started.
    /// </summary>
    /// <returns>True when the consent dialog should be shown.</returns>
    public bool OnUiReady()
    {
        if (!_active)
            return false;

        _uiReady = true;

        if (_store.ConsentSetting && !_store.ExplicitConsent)
        {
            WriteSetting(false);
            PauseIfStarted();
        }

        bool prompt = !_store.NoticeSeen;

        if (MaySend)
            EnsureRunning();

        return prompt;
    }

    /// <summary>
    /// The user changed the setting outside of the dialog.
    /// </summary>
    public void OnSettingChanged()
    {
        if (!_active || _writingSetting)
            return;

        if (_store.ConsentSetting)
        {
            _store.ExplicitConsent = true;
            _store.Save();

            if (_uiReady)
                EnsureRunning();
        }
        else
        {
            PauseIfStarted();
        }
    }

    /// <summary>
    /// The user answered the consent dialog.
    /// </summary>
    public void OnConsentAnswered(bool accepted)
    {
        if (!_active)
            return;

        _store.NoticeSeen = true;
        _store.ExplicitConsent = accepted;
        _store.Save();
        WriteSetting(accepted);

        if (!accepted)
            PauseIfStarted();
        else if (_uiReady)
            EnsureRunning();
    }

    /// <summary>
    /// Pauses the reporter and ignores all later events.
    /// </summary>
    public void Shutdown()
    {
        _active = false;
        _uiReady = false;
        PauseIfStarted();
    }

    private void WriteSetting(bool value)
    {
        _writingSetting = true;
        try
        {
            _store.ConsentSetting = value;
        }
        finally
        {
            _writingSetting = false;
        }
    }

    private void EnsureRunning()
    {
        if (!MaySend)
            return;

        if (_reporter.IsStarted)
            _reporter.Resume();
        else
            _reporter.Start();
    }

    private void PauseIfStarted()
    {
        if (_reporter.IsStarted)
            _reporter.Pause();
    }
}
