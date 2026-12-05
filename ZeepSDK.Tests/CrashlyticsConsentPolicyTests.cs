using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using ZeepSDK.Crashlytics;

namespace ZeepSDK.Tests;

public class CrashlyticsConsentPolicyTests
{
    private readonly InMemoryConsentStore store = new();
    private readonly InMemoryCrashReporter reporter = new();
    private CrashlyticsConsentPolicy policy;

    private CrashlyticsConsentPolicy CreatePolicy(bool setting = false, bool explicitConsent = false,
        bool noticeSeen = false)
    {
        store.Seed(setting, explicitConsent, noticeSeen);
        policy = new CrashlyticsConsentPolicy(store, reporter);
        // BepInEx raises SettingChanged synchronously from the Value setter, including for the
        // policy's own writes. Wire the in-memory store the same way so re-entry is exercised.
        store.SettingChanged += policy.OnSettingChanged;
        return policy;
    }

    [Fact]
    public void FirstRunPromptsAndDoesNotStartReporter()
    {
        CreatePolicy();

        bool prompt = policy.OnUiReady();

        Assert.True(prompt);
        Assert.True(policy.IsPromptPending);
        Assert.Empty(reporter.Calls);
        Assert.False(policy.MaySend);
        Assert.False(policy.CanSend);
    }

    [Fact]
    public void FirstRunAcceptPersistsDecisionAndStartsReporterOnce()
    {
        CreatePolicy();
        policy.OnUiReady();

        policy.OnConsentAnswered(true);

        Assert.True(store.ConsentSetting);
        Assert.True(store.ExplicitConsent);
        Assert.True(store.NoticeSeen);
        Assert.True(store.SavedSinceLastCheck());
        Assert.Equal(["start"], reporter.Calls);
        Assert.False(policy.IsPromptPending);
        Assert.True(policy.MaySend);
        Assert.True(policy.CanSend);
    }

    [Fact]
    public void FirstRunDeclinePersistsDecisionAndNeverStartsReporter()
    {
        CreatePolicy();
        policy.OnUiReady();

        policy.OnConsentAnswered(false);

        Assert.False(store.ConsentSetting);
        Assert.False(store.ExplicitConsent);
        Assert.True(store.NoticeSeen);
        Assert.True(store.SavedSinceLastCheck());
        Assert.Empty(reporter.Calls);
        Assert.False(policy.IsPromptPending);
        Assert.False(policy.MaySend);
    }

    [Fact]
    public void AcceptWhenAlreadyRunningOnlyResumes()
    {
        // Toggled on before the UI was ready, then accepted in the dialog: the setting
        // does not change, so no SettingChanged fires; the running reporter is resumed once.
        CreatePolicy();
        store.ConsentSetting = true;
        policy.OnUiReady();
        reporter.Calls.Clear();

        policy.OnConsentAnswered(true);

        Assert.Equal(["resume"], reporter.Calls);
        Assert.True(policy.CanSend);
    }

    [Fact]
    public void DeclineAfterRunningPausesReporterAndRevokesExplicitConsent()
    {
        CreatePolicy(setting: true, explicitConsent: true);
        policy.OnUiReady();
        reporter.Calls.Clear();

        policy.OnConsentAnswered(false);

        Assert.Equal(["pause"], reporter.Calls);
        Assert.False(store.ConsentSetting);
        Assert.False(store.ExplicitConsent);
        Assert.False(policy.MaySend);
        Assert.False(policy.CanSend);
    }

    [Fact]
    public void ReturningUserWithExplicitConsentStartsWithoutPrompt()
    {
        CreatePolicy(setting: true, explicitConsent: true, noticeSeen: true);

        bool prompt = policy.OnUiReady();

        Assert.False(prompt);
        Assert.False(policy.IsPromptPending);
        Assert.Equal(["start"], reporter.Calls);
        Assert.True(policy.CanSend);
    }

    [Fact]
    public void UiReadyAgainResumesRunningReporter()
    {
        CreatePolicy(setting: true, explicitConsent: true, noticeSeen: true);
        policy.OnUiReady();

        policy.OnUiReady();

        Assert.Equal(["start", "resume"], reporter.Calls);
    }

    [Fact]
    public void ReturningUserWhoDeclinedStaysOff()
    {
        CreatePolicy(setting: false, explicitConsent: false, noticeSeen: true);

        bool prompt = policy.OnUiReady();

        Assert.False(prompt);
        Assert.Empty(reporter.Calls);
        Assert.False(policy.MaySend);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyConsentWithoutExplicitChoiceIsResetAndNotSent(bool noticeSeen)
    {
        CreatePolicy(setting: true, explicitConsent: false, noticeSeen: noticeSeen);
        Assert.False(policy.MaySend);

        bool prompt = policy.OnUiReady();

        Assert.False(store.ConsentSetting);
        Assert.False(store.ExplicitConsent);
        Assert.Equal(!noticeSeen, prompt);
        Assert.Empty(reporter.Calls);
        Assert.False(policy.MaySend);
    }

    [Fact]
    public void LegacyConsentResetPausesAlreadyRunningReporter()
    {
        // Explicit consent revoked out-of-band (for example by editing PlayerPrefs) while
        // the reporter was running: the next UI-ready resets the setting and pauses.
        CreatePolicy(setting: true, explicitConsent: true, noticeSeen: true);
        policy.OnUiReady();
        store.Seed(setting: true, explicitConsent: false, noticeSeen: true);
        reporter.Calls.Clear();

        policy.OnUiReady();

        Assert.False(store.ConsentSetting);
        Assert.Equal(["pause"], reporter.Calls);
        Assert.False(policy.CanSend);
    }

    [Fact]
    public void TogglingOnBeforeUiReadyRecordsExplicitConsentButWaitsToStart()
    {
        CreatePolicy();

        store.ConsentSetting = true;

        Assert.True(store.ExplicitConsent);
        Assert.False(store.NoticeSeen);
        Assert.True(store.SavedSinceLastCheck());
        Assert.Empty(reporter.Calls);
        Assert.True(policy.MaySend);
        Assert.False(policy.CanSend);

        bool prompt = policy.OnUiReady();

        // The notice has not been answered, so the dialog is still shown.
        Assert.True(prompt);
        Assert.Equal(["start"], reporter.Calls);
        Assert.True(policy.CanSend);
    }

    [Fact]
    public void TogglingOffBeforeUiReadyDoesNothing()
    {
        CreatePolicy(setting: true, explicitConsent: true, noticeSeen: true);

        store.ConsentSetting = false;

        Assert.Empty(reporter.Calls);
        Assert.True(store.ExplicitConsent);
        Assert.False(policy.MaySend);
    }

    [Fact]
    public void TogglingOffWhileRunningPausesAndVetoesSending()
    {
        CreatePolicy(setting: true, explicitConsent: true, noticeSeen: true);
        policy.OnUiReady();
        reporter.Calls.Clear();

        store.ConsentSetting = false;

        Assert.Equal(["pause"], reporter.Calls);
        Assert.False(policy.MaySend);
        Assert.False(policy.CanSend);
        // Turning the setting off does not clear the explicit choice; the setting is the switch.
        Assert.True(store.ExplicitConsent);
    }

    [Fact]
    public void TogglingBackOnResumesPausedReporter()
    {
        CreatePolicy(setting: true, explicitConsent: true, noticeSeen: true);
        policy.OnUiReady();
        store.ConsentSetting = false;
        reporter.Calls.Clear();

        store.ConsentSetting = true;

        Assert.Equal(["resume"], reporter.Calls);
        Assert.True(policy.CanSend);
    }

    [Fact]
    public void TogglingOnAfterDecliningStartsReporter()
    {
        CreatePolicy();
        policy.OnUiReady();
        policy.OnConsentAnswered(false);

        store.ConsentSetting = true;

        Assert.True(store.ExplicitConsent);
        Assert.Equal(["start"], reporter.Calls);
        Assert.True(policy.CanSend);
    }

    [Fact]
    public void FailedStartIsRetriedOnNextOptIn()
    {
        reporter.StartSucceeds = false;
        CreatePolicy(setting: true, explicitConsent: true, noticeSeen: true);
        policy.OnUiReady();
        Assert.False(policy.CanSend);

        reporter.StartSucceeds = true;
        store.ConsentSetting = false;
        store.ConsentSetting = true;

        Assert.Equal(["start", "start"], reporter.Calls);
        Assert.True(policy.CanSend);
    }

    [Fact]
    public void ShutdownPausesReporterAndIgnoresLaterEvents()
    {
        CreatePolicy(setting: true, explicitConsent: true);
        policy.OnUiReady();
        reporter.Calls.Clear();

        policy.Shutdown();
        bool prompt = policy.OnUiReady();
        store.ConsentSetting = false;
        store.ConsentSetting = true;
        policy.OnConsentAnswered(true);

        Assert.Equal(["pause"], reporter.Calls);
        Assert.False(prompt);
        Assert.False(policy.IsPromptPending);
    }

    [Fact]
    public void ShutdownBeforeStartDoesNotTouchReporter()
    {
        CreatePolicy();

        policy.Shutdown();

        Assert.Empty(reporter.Calls);
    }

    private enum Step
    {
        UiReady,
        ToggleOn,
        ToggleOff,
        Accept,
        Decline,
    }

    public static IEnumerable<object[]> InitialStates()
    {
        foreach (bool setting in new[] { false, true })
        foreach (bool explicitConsent in new[] { false, true })
        foreach (bool noticeSeen in new[] { false, true })
            yield return [setting, explicitConsent, noticeSeen];
    }

    [Theory]
    [MemberData(nameof(InitialStates))]
    public void NeverRunsOrSendsWithoutExplicitOptIn(bool setting, bool explicitConsent, bool noticeSeen)
    {
        Step[] steps = Enum.GetValues<Step>();
        foreach (Step[] sequence in Sequences(steps, 4))
        {
            InMemoryConsentStore localStore = new();
            InMemoryCrashReporter localReporter = new();
            localStore.Seed(setting, explicitConsent, noticeSeen);
            CrashlyticsConsentPolicy localPolicy = new(localStore, localReporter);
            localStore.SettingChanged += localPolicy.OnSettingChanged;

            // An opt-in is either a pre-existing explicit consent paired with the setting,
            // or an explicit action taken during this session.
            bool optedIn = setting && explicitConsent;
            string trace = $"[{setting},{explicitConsent},{noticeSeen}] {string.Join(",", sequence)}";

            foreach (Step step in sequence)
            {
                switch (step)
                {
                    case Step.UiReady:
                        localPolicy.OnUiReady();
                        break;
                    case Step.ToggleOn:
                        localStore.ConsentSetting = true;
                        optedIn = true;
                        break;
                    case Step.ToggleOff:
                        localStore.ConsentSetting = false;
                        optedIn = false;
                        break;
                    case Step.Accept:
                        localPolicy.OnConsentAnswered(true);
                        optedIn = true;
                        break;
                    case Step.Decline:
                        localPolicy.OnConsentAnswered(false);
                        optedIn = false;
                        break;
                }

                if (localPolicy.MaySend)
                {
                    Assert.True(optedIn, trace);
                    Assert.True(localStore.ConsentSetting && localStore.ExplicitConsent, trace);
                }

                if (!optedIn)
                    Assert.False(localPolicy.CanSend, trace);

                if (localReporter.IsRunning)
                    Assert.True(localPolicy.MaySend, trace);
            }
        }
    }

    private static IEnumerable<Step[]> Sequences(Step[] steps, int maxLength)
    {
        IEnumerable<Step[]> current = [[]];
        for (int length = 1; length <= maxLength; length++)
        {
            current = current.SelectMany(prefix => steps.Select(step => prefix.Append(step).ToArray())).ToList();
            foreach (Step[] sequence in current)
                yield return sequence;
        }
    }

    private sealed class InMemoryConsentStore : ICrashlyticsConsentStore
    {
        private bool consentSetting;
        private bool saved;

        public event Action SettingChanged;

        public bool ConsentSetting
        {
            get => consentSetting;
            set
            {
                // Mirrors BepInEx ConfigEntry<T>.Value: only raises when the value changes.
                if (consentSetting == value)
                    return;
                consentSetting = value;
                SettingChanged?.Invoke();
            }
        }

        public bool ExplicitConsent { get; set; }
        public bool NoticeSeen { get; set; }

        public void Save()
        {
            saved = true;
        }

        public void Seed(bool setting, bool explicitConsent, bool noticeSeen)
        {
            consentSetting = setting;
            ExplicitConsent = explicitConsent;
            NoticeSeen = noticeSeen;
            saved = false;
        }

        public bool SavedSinceLastCheck()
        {
            bool result = saved;
            saved = false;
            return result;
        }
    }

    private sealed class InMemoryCrashReporter : ICrashReporter
    {
        public List<string> Calls { get; } = new();
        public bool StartSucceeds { get; set; } = true;
        public bool IsStarted { get; private set; }
        public bool IsRunning { get; private set; }

        public void Start()
        {
            Calls.Add("start");
            if (!StartSucceeds)
                return;
            IsStarted = true;
            IsRunning = true;
        }

        public void Resume()
        {
            Calls.Add("resume");
            IsRunning = true;
        }

        public void Pause()
        {
            Calls.Add("pause");
            IsRunning = false;
        }
    }
}
