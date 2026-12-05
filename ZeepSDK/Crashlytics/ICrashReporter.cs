namespace ZeepSDK.Crashlytics;

/// <summary>
/// The crash reporting backend driven by <see cref="CrashlyticsConsentPolicy"/>.
/// </summary>
internal interface ICrashReporter
{
    bool IsStarted { get; }

    /// <summary>
    /// Starts the reporter. May fail without throwing, leaving <see cref="IsStarted"/> false.
    /// </summary>
    void Start();

    void Resume();

    void Pause();
}
