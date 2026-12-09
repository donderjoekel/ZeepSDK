using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using JetBrains.Annotations;
using Steamworks;
using UnityEngine;
using ZeepSDK.BugReporting.Patches;
using ZeepSDK.Crashlytics.Sentry;
using ZeepSDK.External.Cysharp.Threading.Tasks;
using ZeepSDK.UI;
using ZeepSDK.Utilities;

namespace ZeepSDK.Crashlytics;

/// <summary>
/// An API for dealing with crashlytics
/// </summary>
[PublicAPI]
public static class CrashlyticsApi
{
    private const string ExplicitConsentKey = "ZeepSDK.HasExplicitCrashlyticsConsent3";
    private const string NoticeSeenKey = "ZeepSDK.HasSeenCrashlyticsNotice3";

    // Consent keys of Bugsnag-era builds. Deleted so that rolling back to such a build asks again instead
    // of reusing an old Bugsnag approval together with a "Crashlytics Enabled" set for GlitchTip.
    private static readonly string[] LegacyConsentKeys =
    [
        "ZeepSDK.HasExplicitCrashlyticsConsent2",
        "ZeepSDK.HasSeenCrashlyticsNotice2",
    ];
    private const string ClientName = "zeepsdk";
    private static readonly TimeSpan NetworkTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan TerminatingFlushTimeout = TimeSpan.FromSeconds(2);
    private static readonly ManualLogSource _logger = LoggerFactory.GetLogger(typeof(CrashlyticsApi));

    private static CrashlyticsConsentDrawer _consentDrawer;
    private static bool _canInitialize;
    private static bool _initialized;
    private static SentryReporter _reporter;

    // PlayerPrefs may only be read on the main thread, so the consent state that background threads
    // (log callbacks, the sender) check is mirrored here.
    private static volatile bool _consentSnapshot;

    [ThreadStatic] private static bool _isReporting;

    internal static void Initialize()
    {
        Shutdown();
        _initialized = true;
        OpenUIOnStart_Start.Postfixed += OnPostfix;
        Plugin.Instance.ConsentToCrashlytics.SettingChanged += OnConsentSettingChanged;
    }

    internal static void Shutdown()
    {
        OpenUIOnStart_Start.Postfixed -= OnPostfix;

        if (Plugin.Instance?.ConsentToCrashlytics != null)
            Plugin.Instance.ConsentToCrashlytics.SettingChanged -= OnConsentSettingChanged;

        _initialized = false;
        _canInitialize = false;
        if (_consentDrawer != null)
        {
            UIApi.RemoveZeepGUIDrawer(_consentDrawer);
            _consentDrawer.Dispose();
            _consentDrawer = null;
        }

        StopReporter();
    }

    /// <summary>
    /// Allows you to leave an extra breadcrumb in the crashlytics report
    /// </summary>
    /// <param name="message"></param>
    /// <param name="metadata"></param>
    public static void LeaveBreadcrumb(string message, Dictionary<string,object> metadata = null)
    {
        try
        {
            if (CanSend())
                _reporter?.AddBreadcrumb(message, "manual", "default", SentryLevel.Info, metadata);
        }
        catch (Exception e)
        {
            _logger.LogWarning($"Failed to leave breadcrumb: {e.Message}");
        }
    }

    /// <summary>
    /// Allows you to notify crashlytics of an exception that happened
    /// </summary>
    /// <param name="exception"></param>
    public static void Notify(Exception exception)
    {
        try
        {
            if (CanSend())
                _reporter?.CaptureException(exception, true, "notify");
        }
        catch (Exception e)
        {
            _logger.LogWarning($"Failed to report exception: {e.Message}");
        }
    }

    private static void OnPostfix(OpenUIOnStart instance)
    {
        _canInitialize = true;
        DeleteLegacyConsentKeys();

        if (PlayerPrefs.GetInt(ExplicitConsentKey, 0) != 1 && Plugin.Instance.ConsentToCrashlytics.Value)
            Plugin.Instance.ConsentToCrashlytics.Value = false;

        if (PlayerPrefs.GetInt(NoticeSeenKey, 0) == 0)
        {
            ShowCrashlyticsConsent(instance).Forget(exception =>
                _logger.LogError($"Failed to show crash reporting consent dialog: {exception}"));
        }

        RefreshConsentSnapshot();
        if (HasConsent())
        {
            _logger.LogInfo("Initializing crash reporting");
            StartReporter();
        }
    }

    private static void DeleteLegacyConsentKeys()
    {
        bool deleted = false;
        foreach (string key in LegacyConsentKeys)
        {
            if (!PlayerPrefs.HasKey(key))
                continue;

            PlayerPrefs.DeleteKey(key);
            deleted = true;
        }

        if (deleted)
            PlayerPrefs.Save();
    }

    private static void OnConsentSettingChanged(object sender, EventArgs args)
    {
        if (Plugin.Instance.ConsentToCrashlytics.Value)
        {
            PlayerPrefs.SetInt(ExplicitConsentKey, 1);
            PlayerPrefs.Save();
            RefreshConsentSnapshot();

            if (_canInitialize)
                StartReporter();
        }
        else
        {
            RefreshConsentSnapshot();
            StopReporter();
        }
    }

    private static void ApplyConsentDecision(bool accepted)
    {
        PlayerPrefs.SetInt(NoticeSeenKey, 1);
        PlayerPrefs.SetInt(ExplicitConsentKey, accepted ? 1 : 0);
        PlayerPrefs.Save();

        bool settingChanged = Plugin.Instance.ConsentToCrashlytics.Value != accepted;
        Plugin.Instance.ConsentToCrashlytics.Value = accepted;
        RefreshConsentSnapshot();

        if (accepted && !settingChanged && _canInitialize)
            StartReporter();
        else if (!accepted)
            StopReporter();
    }

    private static bool HasConsent()
    {
        return Plugin.Instance?.ConsentToCrashlytics?.Value == true &&
               PlayerPrefs.GetInt(ExplicitConsentKey, 0) == 1;
    }

    private static void RefreshConsentSnapshot()
    {
        _consentSnapshot = HasConsent();
    }

    private static bool CanSend()
    {
        return _consentSnapshot && _reporter != null;
    }

    private static void StartReporter()
    {
        RefreshConsentSnapshot();
        if (!_consentSnapshot || _reporter != null)
            return;

        if (!SentryDsn.TryParse(Secrets.SentryDsn, out SentryDsn dsn))
        {
            _logger.LogInfo("Crash reporting is not configured for this build");
            return;
        }

        // Reports carry the player's Steam identity; never send them unencrypted.
        if (dsn.EnvelopeUri.Scheme != Uri.UriSchemeHttps)
        {
            _logger.LogWarning("Crash reporting is disabled: the configured DSN does not use HTTPS");
            return;
        }

        if (!SteamClient.IsValid || !SteamClient.IsLoggedOn)
        {
            _logger.LogWarning("Steam isn't valid");
            return;
        }

        SentryReporter reporter = null;
        try
        {
            VersionScriptableObject v = SteamManager.Instance.version;
            string gameVersion = $"{v.version}.{v.patch}.{v.build}";

            reporter = new SentryReporter(new SentryReporterOptions
            {
                Dsn = dsn,
                Transport = new HttpSentryTransport($"{ClientName}/{MyPluginInfo.PLUGIN_VERSION}", NetworkTimeout),
                HasConsent = () => _consentSnapshot,
                Release = gameVersion,
                SdkName = ClientName,
                SdkVersion = MyPluginInfo.PLUGIN_VERSION,
                LogWarning = message => _logger.LogWarning(message),
                LogInfo = message => _logger.LogInfo(message),
                LogDebug = message => _logger.LogDebug(message),
            });

            reporter.SetUser(new SentryUser
            {
                Id = SteamClient.SteamId.Value.ToString(),
                Username = SteamClient.Name,
            });
            reporter.SetTag("release", gameVersion);
            reporter.SetTag("game_version", gameVersion);
            reporter.SetTag("zeepsdk_version", MyPluginInfo.PLUGIN_VERSION);
            reporter.SetTag("unity_version", Application.unityVersion);
            reporter.SetContext("mods", Chainloader.PluginInfos.ToDictionary(
                x => x.Value.Metadata.GUID,
                object (y) => $"{y.Value.Metadata.Name} {y.Value.Metadata.Version}"));
            reporter.SetContext("app", new Dictionary<string, object>
            {
                ["app_name"] = Application.productName,
                ["app_version"] = gameVersion,
            });
            reporter.SetContext("os", new Dictionary<string, object>
            {
                ["name"] = SystemInfo.operatingSystem,
            });
            reporter.SetContext("runtime", new Dictionary<string, object>
            {
                ["name"] = "Unity",
                ["version"] = Application.unityVersion,
            });
            reporter.SetContext("device", CollectDeviceContext());
            reporter.AddEnricher(sentryEvent => EventEnrichment.AddAssemblies(sentryEvent));
            reporter.AddEnricher(HarmonyPatchMetadata.Enrich);

            // The release is the version of the mod the error came from, falling back to the game version.
            Dictionary<System.Reflection.Assembly, ModInfo> modsByAssembly = CollectModsByAssembly();
            reporter.AddEnricher(sentryEvent => EventEnrichment.ApplyCulprit(
                sentryEvent,
                EventEnrichment.FindCulprit(sentryEvent, assembly =>
                    assembly != null && modsByAssembly.TryGetValue(assembly, out ModInfo mod) ? mod : null)));

            _reporter = reporter;
            Application.logMessageReceivedThreaded += OnLogMessageReceived;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            _logger.LogInfo("Crash reporting initialized");
        }
        catch (Exception e)
        {
            // The worker thread starts in the constructor; don't leave it parked forever.
            if (!ReferenceEquals(_reporter, reporter))
                reporter?.Dispose();

            _logger.LogError("Failed to initialize crash reporting");
            _logger.LogFatal(e);
        }
    }

    private static void StopReporter()
    {
        Application.logMessageReceivedThreaded -= OnLogMessageReceived;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;

        SentryReporter reporter = Interlocked.Exchange(ref _reporter, null);
        if (reporter == null)
            return;

        reporter.ClearPending();
        reporter.Dispose();
    }

    private static Dictionary<System.Reflection.Assembly, ModInfo> CollectModsByAssembly()
    {
        Dictionary<System.Reflection.Assembly, ModInfo> mods = new();
        foreach (BepInEx.PluginInfo plugin in Chainloader.PluginInfos.Values)
        {
            try
            {
                System.Reflection.Assembly assembly = plugin.Instance != null ? plugin.Instance.GetType().Assembly : null;
                if (assembly == null || mods.ContainsKey(assembly))
                    continue;

                mods[assembly] = new ModInfo(
                    plugin.Metadata.GUID,
                    plugin.Metadata.Name,
                    plugin.Metadata.Version?.ToString());
            }
            catch (Exception e)
            {
                _logger.LogWarning($"Failed to map mod {plugin?.Metadata?.GUID}: {e.Message}");
            }
        }

        return mods;
    }

    private static Dictionary<string, object> CollectDeviceContext()
    {
        Dictionary<string, object> device = new();
        try
        {
            device["model"] = SystemInfo.deviceModel;
            device["processor_type"] = SystemInfo.processorType;
            device["processor_count"] = SystemInfo.processorCount;
            device["memory_size"] = (long)SystemInfo.systemMemorySize * 1024 * 1024;
            device["graphics_device_name"] = SystemInfo.graphicsDeviceName;
            device["graphics_device_version"] = SystemInfo.graphicsDeviceVersion;
            device["graphics_memory_size"] = SystemInfo.graphicsMemorySize;
            device["graphics_shader_level"] = SystemInfo.graphicsShaderLevel;
            Resolution resolution = Screen.currentResolution;
            device["screen_resolution"] = $"{resolution.width}x{resolution.height}";
            device["screen_dpi"] = Screen.dpi;
            device["language"] = Application.systemLanguage.ToString();
        }
        catch (Exception e)
        {
            _logger.LogWarning($"Failed to collect device information: {e.Message}");
        }

        return device;
    }

    private static void OnLogMessageReceived(string condition, string stackTrace, LogType type)
    {
        // Our own warnings can end up in the Unity log; never report about reporting.
        if (_isReporting)
            return;

        _isReporting = true;
        try
        {
            SentryReporter reporter = _reporter;
            if (reporter == null || !_consentSnapshot)
                return;

            if (type == LogType.Exception)
            {
                reporter.CaptureUnityException(condition, stackTrace, false, "unity.log");
            }
            else
            {
                reporter.AddBreadcrumb(condition, "log", "default", MapLogLevel(type),
                    new Dictionary<string, object> { ["logLevel"] = type.ToString() });
            }
        }
        catch
        {
            // Never throw from a log callback.
        }
        finally
        {
            _isReporting = false;
        }
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        if (_isReporting)
            return;

        _isReporting = true;
        try
        {
            SentryReporter reporter = _reporter;
            if (reporter == null || !_consentSnapshot || args.ExceptionObject is not Exception exception)
                return;

            string level = args.IsTerminating ? SentryLevel.Fatal : SentryLevel.Error;
            reporter.CaptureException(exception, false, "AppDomain.UnhandledException", level);

            // Flush even when this event was rejected, so reports queued earlier still get their chance.
            if (args.IsTerminating)
                reporter.Flush(TerminatingFlushTimeout);
        }
        catch
        {
            // Never throw from an unhandled exception handler.
        }
        finally
        {
            _isReporting = false;
        }
    }

    private static string MapLogLevel(LogType type)
    {
        return type switch
        {
            LogType.Error => SentryLevel.Error,
            LogType.Assert => SentryLevel.Error,
            LogType.Warning => SentryLevel.Warning,
            _ => SentryLevel.Info,
        };
    }

    private static bool IsStartupPanelShowing(OpenUIOnStart instance)
    {
        // A destroyed instance (scene change) compares equal to null; nothing is showing then.
        if (instance == null)
            return false;

        return (instance.modPanel != null && instance.modPanel.activeInHierarchy) ||
               (instance.epilepsyPanel != null && instance.epilepsyPanel.activeInHierarchy);
    }

    private static async UniTask ShowCrashlyticsConsent(OpenUIOnStart instance)
    {
        // The mod and epilepsy panels only open on some launches (e.g. the first run, or when the
        // "show again" toggle is on). Waiting for the mod panel's OnDisable hangs forever when it never
        // opened, so wait one frame for Start to settle, then until neither panel is showing.
        await UniTask.NextFrame();
        await UniTask.WaitUntil(() => !IsStartupPanelShowing(instance));

        if (!_initialized || PlayerPrefs.GetInt(NoticeSeenKey, 0) != 0)
            return;

        if (_consentDrawer != null)
        {
            UIApi.RemoveZeepGUIDrawer(_consentDrawer);
            _consentDrawer.Dispose();
        }

        _consentDrawer = new CrashlyticsConsentDrawer(ApplyConsentDecision);
        UIApi.AddZeepGUIDrawer(_consentDrawer);
    }
}
