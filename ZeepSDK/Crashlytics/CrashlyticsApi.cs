using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Logging;
using BugsnagUnity;
using BugsnagUnity.Payload;
using JetBrains.Annotations;
using ZeepSDK.BugReporting.Patches;
using ZeepSDK.External.Cysharp.Threading.Tasks;
using ZeepSDK.External.Cysharp.Threading.Tasks.Triggers;
using ZeepSDK.UI;
using ZeepSDK.Utilities;

namespace ZeepSDK.Crashlytics;

/// <summary>
/// An API for dealing with crashlytics
/// </summary>
[PublicAPI]
public static class CrashlyticsApi
{
    private static readonly ManualLogSource _logger = LoggerFactory.GetLogger(typeof(CrashlyticsApi));
    private static readonly ICrashReporter _reporter = new BugsnagCrashReporter(AddOnSend);
    private static CrashlyticsConsentPolicy _policy;
    private static CrashlyticsConsentDrawer _consentDrawer;

    internal static void Initialize()
    {
        Shutdown();
        _policy = new CrashlyticsConsentPolicy(
            new PlayerPrefsConsentStore(Plugin.Instance.ConsentToCrashlytics),
            _reporter);
        OpenUIOnStart_Start.Postfixed += OnPostfix;
        Plugin.Instance.ConsentToCrashlytics.SettingChanged += OnConsentSettingChanged;
    }

    internal static void Shutdown()
    {
        OpenUIOnStart_Start.Postfixed -= OnPostfix;

        if (Plugin.Instance?.ConsentToCrashlytics != null)
            Plugin.Instance.ConsentToCrashlytics.SettingChanged -= OnConsentSettingChanged;

        if (_consentDrawer != null)
        {
            UIApi.RemoveZeepGUIDrawer(_consentDrawer);
            _consentDrawer.Dispose();
            _consentDrawer = null;
        }

        _policy?.Shutdown();
    }

    /// <summary>
    /// Allows you to leave an extra breadcrumb in the crashlytics report
    /// </summary>
    /// <param name="message"></param>
    /// <param name="metadata"></param>
    public static void LeaveBreadcrumb(string message, Dictionary<string,object> metadata = null)
    {
        if (_policy?.CanSend == true)
            Bugsnag.LeaveBreadcrumb(message, metadata, BreadcrumbType.Manual);
    }

    /// <summary>
    /// Allows you to notify crashlytics of an exception that happened
    /// </summary>
    /// <param name="exception"></param>
    public static void Notify(Exception exception)
    {
        if (_policy?.CanSend == true)
            Bugsnag.Notify(exception);
    }

    private static void OnPostfix(OpenUIOnStart instance)
    {
        CrashlyticsConsentPolicy policy = _policy;
        if (policy == null || !policy.OnUiReady())
            return;

        ShowCrashlyticsConsent(instance, policy).Forget(exception =>
            _logger.LogError($"Failed to show crash reporting consent dialog: {exception}"));
    }

    private static void OnConsentSettingChanged(object sender, EventArgs args)
    {
        _policy?.OnSettingChanged();
    }

    private static bool AddOnSend(IEvent evt)
    {
        if (_policy?.MaySend != true)
            return false;

        HashSet<Assembly> assemblies = [];

        try
        {
            StackFrameAssemblies.Collect(
                evt.Errors.SelectMany(error => error.Stacktrace).Select(frame => frame.Method),
                assemblies);
        }
        finally
        {
            if (assemblies.Count > 0)
            {
                evt.AddMetadata("Assemblies",
                    assemblies.ToDictionary(x => x.GetName().Name, object (y) => y.GetName().Version.ToString()));
            }
        }

        HarmonyPatchMetadata.Enrich(evt);

        return true;
    }

    private static async UniTask ShowCrashlyticsConsent(OpenUIOnStart instance, CrashlyticsConsentPolicy policy)
    {
        await instance.modPanel.GetAsyncDisableTrigger().OnDisableAsync();

        if (policy != _policy || !policy.IsPromptPending)
            return;

        if (_consentDrawer != null)
        {
            UIApi.RemoveZeepGUIDrawer(_consentDrawer);
            _consentDrawer.Dispose();
        }

        _consentDrawer = new CrashlyticsConsentDrawer(policy.OnConsentAnswered);
        UIApi.AddZeepGUIDrawer(_consentDrawer);
    }
}
