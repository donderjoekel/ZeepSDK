using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using BugsnagUnity;
using BugsnagUnity.Payload;
using Steamworks;
using ZeepSDK.Utilities;

namespace ZeepSDK.Crashlytics;

/// <summary>
/// Crash reporter backed by Bugsnag, identified by the Steam user.
/// </summary>
internal sealed class BugsnagCrashReporter : ICrashReporter
{
    private static readonly ManualLogSource _logger = LoggerFactory.GetLogger(typeof(BugsnagCrashReporter));
    private readonly Func<IEvent, bool> _onSendError;

    /// <param name="onSendError">Runs before every event is delivered; returning false vetoes it.</param>
    public BugsnagCrashReporter(Func<IEvent, bool> onSendError)
    {
        _onSendError = onSendError ?? throw new ArgumentNullException(nameof(onSendError));
    }

    public bool IsStarted => Bugsnag.IsStarted();

    public void Start()
    {
        _logger.LogInfo("Initializing bugsnag");

        if (!SteamClient.IsValid || !SteamClient.IsLoggedOn)
        {
            _logger.LogWarning("Steam isn't valid");
            return;
        }

        try
        {
            VersionScriptableObject v = SteamManager.Instance.version;
            MainThreadDispatchBehaviour.InitializeLoop();
            Bugsnag.Start(Secrets.Bugsnag, configuration =>
            {
                configuration.AppVersion = $"{v.version}.{v.patch}.{v.build}";
                configuration.AddOnSendError(_onSendError);

                Dictionary<string, object> modVersions = Chainloader.PluginInfos.ToDictionary(
                    x => x.Value.Metadata.GUID,
                    object (y) => $"{y.Value.Metadata.Name} {y.Value.Metadata.Version}");
                configuration.AddMetadata("Mods", modVersions);
            });

            Bugsnag.SetUser(SteamClient.SteamId.Value.ToString(), null, SteamClient.Name);
            _logger.LogInfo("Bugsnag initialized");
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to initialize bugsnag");
            _logger.LogFatal(e);
        }
    }

    public void Resume()
    {
        Bugsnag.ResumeSession();
    }

    public void Pause()
    {
        Bugsnag.PauseSession();
    }
}
