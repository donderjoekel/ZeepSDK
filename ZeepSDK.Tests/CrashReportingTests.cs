using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Xunit;
using ZeepSDK.Crashlytics.Sentry;

namespace ZeepSDK.Tests;

public sealed class SentryDsnTests
{
    [Fact]
    public void ParsesStandardDsn()
    {
        Assert.True(SentryDsn.TryParse("https://abc123@glitchtip.example.com/42", out SentryDsn dsn));

        Assert.Equal("abc123", dsn.PublicKey);
        Assert.Equal("42", dsn.ProjectId);
        Assert.Equal("https://glitchtip.example.com/api/42/envelope/", dsn.EnvelopeUri.ToString());
    }

    [Fact]
    public void KeepsPortAndPathPrefix()
    {
        Assert.True(SentryDsn.TryParse("http://key@localhost:8000/sentry/7", out SentryDsn dsn));

        Assert.Equal("http://localhost:8000/sentry/api/7/envelope/", dsn.EnvelopeUri.ToString());
    }

    [Fact]
    public void IgnoresLegacySecretKey()
    {
        Assert.True(SentryDsn.TryParse("https://public:secret@example.com/1", out SentryDsn dsn));

        Assert.Equal("public", dsn.PublicKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("NO KEY DEFINED")]
    [InlineData("https://example.com/1")]
    [InlineData("https://key@example.com")]
    [InlineData("https://key@example.com/")]
    [InlineData("ftp://key@example.com/1")]
    [InlineData("https://key@example.com/not a project")]
    public void RejectsEmptyOrInvalidDsn(string value)
    {
        Assert.False(SentryDsn.TryParse(value, out SentryDsn dsn));
        Assert.Null(dsn);
    }

    [Fact]
    public void DropsLegacySecretFromDsnUsedInEnvelopes()
    {
        Assert.True(SentryDsn.TryParse("https://public:secret@example.com:8443/base/1", out SentryDsn dsn));

        Assert.Equal("https://public@example.com:8443/base/1", dsn.Original);
        Assert.DoesNotContain("secret", dsn.Original);
    }

    [Fact]
    public void BuildsAuthHeader()
    {
        SentryDsn.TryParse("https://abc123@example.com/42", out SentryDsn dsn);

        Assert.Equal(
            "Sentry sentry_version=7, sentry_client=zeepsdk/2.7.3, sentry_key=abc123",
            dsn.GetAuthHeader("zeepsdk/2.7.3"));
    }
}

public sealed class SentryEnvelopeTests
{
    [Fact]
    public void SerializesGoldenEnvelope()
    {
        SentryDsn.TryParse("https://abc123@glitchtip.example.com/42", out SentryDsn dsn);
        DateTimeOffset timestamp = new(2026, 12, 9, 10, 11, 12, 345, TimeSpan.Zero);

        SentryEvent sentryEvent = new()
        {
            EventId = "0123456789abcdef0123456789abcdef",
            Timestamp = timestamp,
            Level = SentryLevel.Error,
            Release = "18.10.2087",
            Environment = "production",
            Exception = new SentryExceptionList
            {
                Values =
                [
                    new SentryException
                    {
                        Type = "InvalidOperationException",
                        Module = "System",
                        Value = "boom",
                        Mechanism = new SentryMechanism { Type = "notify", Handled = true },
                        StackTrace = new SentryStackTrace
                        {
                            Frames =
                            [
                                new SentryStackFrame
                                {
                                    Function = "Run()",
                                    Module = "MyMod.Plugin",
                                    FileName = "Plugin.cs",
                                    LineNumber = 12,
                                    InApp = true,
                                    RawMethod = "MyMod.Plugin.Run()",
                                },
                            ],
                        },
                    },
                ],
            },
            Breadcrumbs = new SentryBreadcrumbList
            {
                Values =
                [
                    new SentryBreadcrumb
                    {
                        Timestamp = timestamp,
                        Category = "manual",
                        Message = "loaded",
                        Data = new Dictionary<string, object> { ["count"] = 3 },
                    },
                ],
            },
            User = new SentryUser { Id = "76561198000000000", Username = "Player" },
            Tags = new Dictionary<string, string> { ["release"] = "18.10.2087" },
            Contexts = new Dictionary<string, Dictionary<string, object>>
            {
                ["mods"] = new() { ["com.example.mod"] = "Example 1.0.0" },
            },
            Sdk = new SentrySdkInfo { Name = "zeepsdk", Version = "2.7.3" },
        };

        string envelope = SentryEnvelope.SerializeToString(sentryEvent, dsn, timestamp);

        const string expectedPayload =
            "{\"event_id\":\"0123456789abcdef0123456789abcdef\",\"timestamp\":\"2026-12-09T10:11:12.345Z\"," +
            "\"platform\":\"csharp\",\"level\":\"error\",\"release\":\"18.10.2087\",\"environment\":\"production\"," +
            "\"exception\":{\"values\":[{\"type\":\"InvalidOperationException\",\"value\":\"boom\",\"module\":\"System\"," +
            "\"stacktrace\":{\"frames\":[{\"function\":\"Run()\",\"module\":\"MyMod.Plugin\",\"filename\":\"Plugin.cs\"," +
            "\"lineno\":12,\"in_app\":true}]},\"mechanism\":{\"type\":\"notify\",\"handled\":true}}]}," +
            "\"breadcrumbs\":{\"values\":[{\"timestamp\":\"2026-12-09T10:11:12.345Z\",\"type\":\"default\"," +
            "\"category\":\"manual\",\"message\":\"loaded\",\"level\":\"info\",\"data\":{\"count\":3}}]}," +
            "\"user\":{\"id\":\"76561198000000000\",\"username\":\"Player\"},\"tags\":{\"release\":\"18.10.2087\"}," +
            "\"contexts\":{\"mods\":{\"com.example.mod\":\"Example 1.0.0\"}},\"sdk\":{\"name\":\"zeepsdk\",\"version\":\"2.7.3\"}}";

        string expected =
            "{\"event_id\":\"0123456789abcdef0123456789abcdef\",\"sent_at\":\"2026-12-09T10:11:12.345Z\"," +
            "\"dsn\":\"https://abc123@glitchtip.example.com/42\"}\n" +
            "{\"type\":\"event\",\"content_type\":\"application/json\",\"length\":" +
            Encoding.UTF8.GetByteCount(expectedPayload) + "}\n" +
            expectedPayload + "\n";

        Assert.Equal(expected, envelope);
    }

    [Fact]
    public void IgnoresGlobalJsonDefaults()
    {
        Func<Newtonsoft.Json.JsonSerializerSettings> previous = Newtonsoft.Json.JsonConvert.DefaultSettings;
        Newtonsoft.Json.JsonConvert.DefaultSettings = () => new Newtonsoft.Json.JsonSerializerSettings
        {
            ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
            NullValueHandling = Newtonsoft.Json.NullValueHandling.Include,
        };

        try
        {
            string json = SentryEnvelope.ToJson(new SentryUser { Id = "1" });
            Assert.Equal("{\"id\":\"1\"}", json);
        }
        finally
        {
            Newtonsoft.Json.JsonConvert.DefaultSettings = previous;
        }
    }
}

public sealed class SentryStackTraceTests
{
    [Fact]
    public void ParsesMonoTraceOldestFirst()
    {
        const string trace =
            "  at MyMod.Feature.Explode (System.Int32 value) [0x00010] in <0a1b2c3d>:0 \n" +
            "  at MyMod.Plugin.Update () [0x00001] in C:\\src\\Plugin.cs:42 \n" +
            "  at UnityEngine.Object.Destroy (UnityEngine.Object obj) [0x00000] in <abc>:0 ";

        List<SentryStackFrame> frames = SentryStackTraceParser.Parse(trace);

        Assert.Equal(3, frames.Count);
        Assert.Equal("UnityEngine.Object", frames[0].Module);
        Assert.False(frames[0].InApp);

        Assert.Equal("MyMod.Plugin", frames[1].Module);
        Assert.Equal("Update()", frames[1].Function);
        Assert.Equal("C:\\src\\Plugin.cs", frames[1].FileName);
        Assert.Equal(42, frames[1].LineNumber);
        Assert.True(frames[1].InApp);

        SentryStackFrame top = frames[2];
        Assert.Equal("MyMod.Feature", top.Module);
        Assert.Equal("Explode(System.Int32 value)", top.Function);
        Assert.Null(top.FileName);
        Assert.Null(top.LineNumber);
        Assert.Equal("MyMod.Feature.Explode(System.Int32 value)", top.RawMethod);
    }

    [Fact]
    public void ParsesUnityLogTrace()
    {
        const string trace =
            "MyMod.Plugin:Update () (at ./Plugin.cs:12)\n" +
            "UnityEngine.Debug:LogException(Exception)\n";

        List<SentryStackFrame> frames = SentryStackTraceParser.Parse(trace);

        Assert.Equal(2, frames.Count);
        Assert.Equal("UnityEngine.Debug", frames[0].Module);
        Assert.Equal("LogException(Exception)", frames[0].Function);
        Assert.Equal("MyMod.Plugin", frames[1].Module);
        Assert.Equal("Update()", frames[1].Function);
        Assert.Equal("./Plugin.cs", frames[1].FileName);
        Assert.Equal(12, frames[1].LineNumber);
    }

    [Fact]
    public void ParsesHarmonyDynamicMethodFrame()
    {
        SentryStackFrame frame = SentryStackTraceParser.ParseLine(
            "at (wrapper dynamic-method) GameManager.DMD<GameManager::Update>(GameManager)");

        Assert.Equal("GameManager", frame.Module);
        Assert.Equal("DMD<GameManager::Update>(GameManager)", frame.Function);
        Assert.Contains("DMD<GameManager::Update>", frame.RawMethod);
    }

    [Fact]
    public void ParsesConstructorsAndCompilerGeneratedTypes()
    {
        SentryStackFrame ctor = SentryStackTraceParser.ParseLine("at MyMod.Thing..ctor () [0x00000] in <x>:0");
        SentryStackFrame iterator = SentryStackTraceParser.ParseLine(
            "at MyMod.Plugin+<Load>d__5.MoveNext () [0x00000] in <x>:0");

        Assert.Equal("MyMod.Thing", ctor.Module);
        Assert.Equal(".ctor()", ctor.Function);
        Assert.Equal("MyMod.Plugin+<Load>d__5", iterator.Module);
        Assert.Equal("MoveNext()", iterator.Function);
    }

    [Fact]
    public void CapsFrameCountKeepingThrowSite()
    {
        string trace = string.Join("\n", Enumerable.Range(0, 400).Select(i => $"  at My.Type.M{i} () [0x0] in <x>:0"));

        List<SentryStackFrame> frames = SentryStackTraceParser.Parse(trace);

        Assert.Equal(SentryStackTraceParser.MaxFrames, frames.Count);
        Assert.Equal("M0()", frames[^1].Function);
    }
}

public sealed class SentryExceptionFactoryTests
{
    [Fact]
    public void OrdersChainInnermostFirstWithMechanismOnOutermost()
    {
        Exception exception = Capture(() =>
        {
            try
            {
                throw new ArgumentException("inner");
            }
            catch (Exception e)
            {
                throw new InvalidOperationException("outer", e);
            }
        });

        List<SentryException> values = SentryExceptionFactory.FromException(
            exception, new SentryMechanism { Type = "notify", Handled = true });

        Assert.Equal(2, values.Count);
        Assert.Equal("ArgumentException", values[0].Type);
        Assert.Null(values[0].Mechanism);
        Assert.Equal("InvalidOperationException", values[1].Type);
        Assert.Equal("System", values[1].Module);
        Assert.Equal("outer", values[1].Value);
        Assert.True(values[1].Mechanism.Handled);
        Assert.NotEmpty(values[1].StackTrace.Frames);
        Assert.Contains(values[1].StackTrace.Frames, f => f.Function.Contains("OrdersChainInnermostFirst"));
    }

    [Fact]
    public void UsesFallbackFramesForExceptionThatWasNeverThrown()
    {
        System.Diagnostics.StackFrame[] fallback = new System.Diagnostics.StackTrace(true).GetFrames();

        List<SentryException> values = SentryExceptionFactory.FromException(
            new InvalidOperationException("not thrown"), new SentryMechanism { Type = "notify", Handled = true }, fallback);

        SentryException value = Assert.Single(values);
        Assert.Contains(value.StackTrace.Frames, f => f.Function.StartsWith("UsesFallbackFrames", StringComparison.Ordinal));
    }

    [Fact]
    public void FlattensAggregateExceptions()
    {
        AggregateException aggregate = new(new InvalidOperationException("a"), new ArgumentException("b"));

        List<SentryException> values = SentryExceptionFactory.FromException(aggregate, new SentryMechanism());

        Assert.Equal(new[] { "ArgumentException", "InvalidOperationException", "AggregateException" }, values.Select(v => v.Type));
    }

    [Fact]
    public void ParsesUnityExceptionLog()
    {
        SentryException value = SentryExceptionFactory.FromUnityLog(
            "NullReferenceException: Object reference not set to an instance of an object",
            "MyMod.Plugin.Update () (at <abc>:0)\n",
            new SentryMechanism { Type = "unity.log", Handled = false });

        Assert.Equal("NullReferenceException", value.Type);
        Assert.Equal("Object reference not set to an instance of an object", value.Value);
        Assert.False(value.Mechanism.Handled);
        Assert.Equal("MyMod.Plugin", Assert.Single(value.StackTrace.Frames).Module);
    }

    [Fact]
    public void SplitsQualifiedUnityExceptionType()
    {
        SentryException value = SentryExceptionFactory.FromUnityLog(
            "System.IO.IOException: disk full", string.Empty, new SentryMechanism());

        Assert.Equal("IOException", value.Type);
        Assert.Equal("System.IO", value.Module);
        Assert.Null(value.StackTrace);
    }

    private static Exception Capture(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            return e;
        }

        throw new InvalidOperationException("Expected an exception");
    }
}

public sealed class SentryRateLimitTests
{
    [Theory]
    [InlineData("60:error:key", null, 60)]
    [InlineData("10::organization, 120:transaction:key", null, 10)]
    [InlineData("30:error;default:key, 90:error:key", null, 90)]
    [InlineData(null, "15", 15)]
    [InlineData("", "  7 ", 7)]
    public void ParsesLimits(string sentryHeader, string retryAfter, int expectedSeconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), SentryRateLimit.Parse(sentryHeader, retryAfter));
    }

    [Fact]
    public void ClampsAbsurdLimits()
    {
        Assert.Equal(SentryRateLimit.MaxLimit, SentryRateLimit.Parse("1e300:error:key", null));
        Assert.Equal(SentryRateLimit.MaxLimit, SentryRateLimit.Parse(null, "99999999999"));
    }

    [Fact]
    public void IgnoresLimitsForOtherCategories()
    {
        Assert.Null(SentryRateLimit.Parse("60:transaction:key", null));
    }
}

public sealed class BreadcrumbBufferTests
{
    [Fact]
    public void KeepsOnlyNewestBreadcrumbs()
    {
        BreadcrumbBuffer buffer = new();

        for (int i = 0; i < 150; i++)
            buffer.Add(new SentryBreadcrumb { Message = i.ToString() });

        List<SentryBreadcrumb> snapshot = buffer.Snapshot();
        Assert.Equal(100, snapshot.Count);
        Assert.Equal("50", snapshot[0].Message);
        Assert.Equal("149", snapshot[^1].Message);
    }
}

public sealed class SentryReporterTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    private bool _consent = true;
    private DateTimeOffset _now = Start;
    private int _nextId;
    private readonly FakeTransport _transport = new();

    [Fact]
    public void SendsCapturedExceptionWithScopeAndBreadcrumbs()
    {
        using SentryReporter reporter = CreateReporter();
        reporter.SetUser(new SentryUser { Id = "1", Username = "Player" });
        reporter.SetTag("game_version", "18.10.2087");
        reporter.SetContext("mods", new Dictionary<string, object> { ["a"] = "A 1.0" });
        reporter.AddBreadcrumb("hello", "manual", data: new Dictionary<string, object> { ["obj"] = new Uri("https://x.test/") });

        Assert.True(reporter.CaptureException(new InvalidOperationException("boom"), true, "notify"));
        Assert.Equal(1, reporter.ProcessPending());

        JObject payload = Assert.Single(_transport.Payloads);
        Assert.Equal("boom", (string)payload["exception"]["values"][0]["value"]);
        Assert.Equal("Player", (string)payload["user"]["username"]);
        Assert.Equal("18.10.2087", (string)payload["tags"]["game_version"]);
        Assert.Equal("18.10.2087", (string)payload["release"]);
        Assert.Equal("A 1.0", (string)payload["contexts"]["mods"]["a"]);
        Assert.Equal("hello", (string)payload["breadcrumbs"]["values"][0]["message"]);
        Assert.Equal("https://x.test/", (string)payload["breadcrumbs"]["values"][0]["data"]["obj"]);
    }

    [Fact]
    public void CapsBreadcrumbsAtOneHundred()
    {
        using SentryReporter reporter = CreateReporter();

        for (int i = 0; i < 130; i++)
            reporter.AddBreadcrumb($"crumb {i}", "manual");

        reporter.CaptureException(new Exception("x"), true, "notify");
        reporter.ProcessPending();

        JArray crumbs = (JArray)_transport.Payloads.Single()["breadcrumbs"]["values"];
        Assert.Equal(100, crumbs.Count);
        Assert.Equal("crumb 30", (string)crumbs[0]["message"]);
    }

    [Fact]
    public void CapturesNothingWithoutConsent()
    {
        _consent = false;
        using SentryReporter reporter = CreateReporter();

        reporter.AddBreadcrumb("hidden", "manual");
        Assert.False(reporter.CaptureException(new Exception("x"), true, "notify"));
        Assert.False(reporter.CaptureUnityException("Exception: x", "", false, "unity.log"));

        Assert.Equal(0, reporter.BreadcrumbCount);
        Assert.Equal(0, reporter.QueuedCount);
        reporter.ProcessPending();
        Assert.Equal(0, _transport.Calls);
    }

    [Fact]
    public void DropsQueuedEventsWhenConsentIsRevokedBeforeSending()
    {
        using SentryReporter reporter = CreateReporter();
        Assert.True(reporter.CaptureException(new Exception("x"), true, "notify"));

        _consent = false;
        reporter.ProcessPending();

        Assert.Equal(0, _transport.Calls);
    }

    [Fact]
    public void ClearPendingDropsQueueAndBreadcrumbs()
    {
        using SentryReporter reporter = CreateReporter();
        reporter.AddBreadcrumb("a", "manual");
        reporter.CaptureException(new Exception("x"), true, "notify");

        reporter.ClearPending();

        Assert.Equal(0, reporter.QueuedCount);
        Assert.Equal(0, reporter.BreadcrumbCount);
    }

    [Fact]
    public void SuppressesDuplicatesWithinWindow()
    {
        using SentryReporter reporter = CreateReporter();

        Assert.True(reporter.CaptureUnityException("Exception: same", "A.B:C ()", false, "unity.log"));
        Assert.False(reporter.CaptureUnityException("Exception: same", "A.B:C ()", false, "unity.log"));

        _now += TimeSpan.FromSeconds(6);
        Assert.True(reporter.CaptureUnityException("Exception: same", "A.B:C ()", false, "unity.log"));
    }

    [Fact]
    public void CapsEventsPerSession()
    {
        using SentryReporter reporter = CreateReporter(o =>
        {
            o.MaxEventsPerSession = 3;
            o.MaxQueuedEvents = 100;
        });

        int accepted = Enumerable.Range(0, 10)
            .Count(i => reporter.CaptureUnityException($"Exception: {i}", "", false, "unity.log"));

        Assert.Equal(3, accepted);
    }

    [Fact]
    public void CapsQueueLength()
    {
        using SentryReporter reporter = CreateReporter(o => o.MaxQueuedEvents = 2);

        for (int i = 0; i < 5; i++)
            reporter.CaptureUnityException($"Exception: {i}", "", false, "unity.log");

        Assert.Equal(2, reporter.QueuedCount);
    }

    [Fact]
    public void EventsRejectedForFullQueueDoNotUseSessionBudget()
    {
        using SentryReporter reporter = CreateReporter(o =>
        {
            o.MaxQueuedEvents = 1;
            o.MaxEventsPerSession = 2;
        });

        Assert.True(reporter.CaptureUnityException("Exception: a", "", false, "unity.log"));
        Assert.False(reporter.CaptureUnityException("Exception: b", "", false, "unity.log"));
        reporter.ProcessPending();

        // "b" was dropped for the full queue, so it is neither deduplicated nor counted.
        Assert.True(reporter.CaptureUnityException("Exception: b", "", false, "unity.log"));
    }

    [Fact]
    public void StopsSendingWhileRateLimited()
    {
        _transport.NextResults.Enqueue(new SentryTransportResult(429, TimeSpan.FromSeconds(60), ""));
        using SentryReporter reporter = CreateReporter();

        reporter.CaptureUnityException("Exception: 1", "", false, "unity.log");
        reporter.ProcessPending();
        Assert.Equal(1, _transport.Calls);

        // While paused, new reports wait in the queue instead of being discarded.
        _now += TimeSpan.FromSeconds(30);
        reporter.CaptureUnityException("Exception: 2", "", false, "unity.log");
        reporter.ProcessPending();
        Assert.Equal(1, _transport.Calls);
        Assert.Equal(1, reporter.QueuedCount);

        _now += TimeSpan.FromSeconds(31);
        reporter.CaptureUnityException("Exception: 3", "", false, "unity.log");
        reporter.ProcessPending();
        Assert.Equal(3, _transport.Calls);
        Assert.Equal(0, reporter.QueuedCount);
    }

    [Fact]
    public void ManualFlushReportsEventsLeftQueuedDuringBackoff()
    {
        _transport.NextResults.Enqueue(new SentryTransportResult(503, null, ""));
        using SentryReporter reporter = CreateReporter();
        reporter.CaptureUnityException("Exception: 1", "", false, "unity.log");
        reporter.CaptureUnityException("Exception: 2", "", false, "unity.log");

        Assert.False(reporter.Flush(TimeSpan.FromSeconds(1)));
        Assert.Equal(1, reporter.QueuedCount);

        _now += TimeSpan.FromSeconds(31);
        Assert.True(reporter.Flush(TimeSpan.FromSeconds(1)));
        Assert.Equal(2, _transport.Calls);
    }

    [Fact]
    public void HonoursRateLimitOnSuccessfulResponse()
    {
        _transport.NextResults.Enqueue(new SentryTransportResult(200, TimeSpan.FromSeconds(60), "{}"));
        using SentryReporter reporter = CreateReporter();

        Send(reporter, "1");
        Send(reporter, "2");
        Assert.Equal(1, _transport.Calls);

        _now += TimeSpan.FromSeconds(61);
        reporter.ProcessPending();
        Assert.Equal(2, _transport.Calls);
    }

    [Fact]
    public void BacksOffExponentiallyAfterFailures()
    {
        _transport.NextResults.Enqueue(new SentryTransportResult(500, null, ""));
        _transport.NextResults.Enqueue(new SentryTransportResult(503, null, ""));
        using SentryReporter reporter = CreateReporter();

        Send(reporter, "1");
        Assert.Equal(1, _transport.Calls);

        _now += TimeSpan.FromSeconds(31);
        Send(reporter, "2");
        Assert.Equal(2, _transport.Calls);

        // The second failure doubles the backoff to 60 seconds; "3" waits in the queue meanwhile.
        _now += TimeSpan.FromSeconds(31);
        Send(reporter, "3");
        Assert.Equal(2, _transport.Calls);

        _now += TimeSpan.FromSeconds(30);
        reporter.ProcessPending();
        Assert.Equal(3, _transport.Calls);
        Assert.Contains("3", (string)_transport.Payloads[^1]["exception"]["values"][0]["value"]);
    }

    [Fact]
    public void BacksOffWhenTransportThrows()
    {
        _transport.Throw = true;
        using SentryReporter reporter = CreateReporter();

        Send(reporter, "1");
        _transport.Throw = false;
        Send(reporter, "2");

        Assert.Equal(1, _transport.Calls);
        Assert.Equal(1, reporter.QueuedCount);
    }

    [Fact]
    public void RunsEnrichersAndSurvivesFailingOnes()
    {
        using SentryReporter reporter = CreateReporter();
        reporter.AddEnricher(_ => throw new InvalidOperationException("enricher broke"));
        reporter.AddEnricher(e => e.Contexts["extra"] = new Dictionary<string, object> { ["ok"] = true });

        Send(reporter, "1");

        Assert.True((bool)_transport.Payloads.Single()["contexts"]["extra"]["ok"]);
    }

    [Fact]
    public void BackgroundWorkerSendsAndFlushes()
    {
        using SentryReporter reporter = CreateReporter(o => o.StartWorker = true);

        reporter.CaptureException(new Exception("threaded"), false, "AppDomain.UnhandledException", SentryLevel.Fatal);

        Assert.True(reporter.Flush(TimeSpan.FromSeconds(5)));
        JObject payload = Assert.Single(_transport.Payloads);
        Assert.Equal("fatal", (string)payload["level"]);
        Assert.False((bool)payload["exception"]["values"][0]["mechanism"]["handled"]);
    }

    [Fact]
    public void DistinguishesDifferentRootCausesFromSameThrowSite()
    {
        using SentryReporter reporter = CreateReporter();

        Assert.True(reporter.CaptureException(new Exception("failed", new ArgumentException("a")), true, "notify"));
        Assert.False(reporter.CaptureException(new Exception("failed", new ArgumentException("a")), true, "notify"));
        Assert.True(reporter.CaptureException(new Exception("failed", new InvalidOperationException("b")), true, "notify"));
    }

    [Fact]
    public void RedactsPasswordBreadcrumbData()
    {
        using SentryReporter reporter = CreateReporter();
        reporter.AddBreadcrumb("login", "manual", data: new Dictionary<string, object>
        {
            ["Password"] = "hunter2",
            ["serverPassword"] = 1234,
            ["user"] = "player",
        });

        Send(reporter, "1");

        JToken data = _transport.Payloads.Single()["breadcrumbs"]["values"][0]["data"];
        Assert.Equal(SentryReporter.RedactedValue, (string)data["Password"]);
        Assert.Equal(SentryReporter.RedactedValue, (string)data["serverPassword"]);
        Assert.Equal("player", (string)data["user"]);
        Assert.DoesNotContain("hunter2", _transport.Payloads.Single().ToString());
    }

    [Fact]
    public void BackgroundWorkerKeepsEventsQueuedDuringBackoff()
    {
        _transport.NextResults.Enqueue(new SentryTransportResult(503, null, ""));
        using SentryReporter reporter = CreateReporter(o => o.StartWorker = true);

        reporter.CaptureUnityException("Exception: 1", "", false, "unity.log");
        Assert.True(reporter.Flush(TimeSpan.FromSeconds(5)));
        reporter.CaptureUnityException("Exception: 2", "", false, "unity.log");

        // The clock is frozen inside the 30 s backoff, so the worker must leave "2" queued.
        Assert.False(reporter.Flush(TimeSpan.FromMilliseconds(300)));
        Assert.Equal(1, _transport.Calls);
        Assert.Equal(1, reporter.QueuedCount);
    }

    [Fact]
    public void SanitizesNonPrimitiveValues()
    {
        Assert.Equal(5, SentryReporter.SanitizeValue(5));
        Assert.Equal("text", SentryReporter.SanitizeValue("text"));
        Assert.Equal("1.2.3", SentryReporter.SanitizeValue(new Version(1, 2, 3)));
        Assert.Equal(typeof(ThrowingToString).FullName, SentryReporter.SanitizeValue(new ThrowingToString()));
    }

    private void Send(SentryReporter reporter, string message)
    {
        reporter.CaptureUnityException($"Exception: {message}", "", false, "unity.log");
        reporter.ProcessPending();
    }

    private SentryReporter CreateReporter(Action<SentryReporterOptions> configure = null)
    {
        SentryDsn.TryParse("https://key@example.com/1", out SentryDsn dsn);
        SentryReporterOptions options = new()
        {
            Dsn = dsn,
            Transport = _transport,
            HasConsent = () => _consent,
            Release = "18.10.2087",
            SdkVersion = "2.7.3",
            StartWorker = false,
            Clock = () => _now,
            EventIdFactory = () => (++_nextId).ToString("x32"),
        };
        configure?.Invoke(options);
        return new SentryReporter(options);
    }

    private sealed class ThrowingToString
    {
        public override string ToString() => throw new InvalidOperationException();
    }

    private sealed class FakeTransport : ISentryTransport
    {
        private readonly object _lock = new();

        public Queue<SentryTransportResult> NextResults { get; } = new();
        public List<JObject> Payloads { get; } = new();
        public bool Throw { get; set; }
        public int Calls { get; private set; }

        public SentryTransportResult Send(SentryDsn dsn, byte[] envelope)
        {
            lock (_lock)
            {
                Calls++;
                if (Throw)
                    throw new System.Net.WebException("offline");

                string[] lines = Encoding.UTF8.GetString(envelope).Split('\n');
                Assert.Equal("event", (string)JObject.Parse(lines[1])["type"]);
                Payloads.Add(JObject.Parse(lines[2]));
                return NextResults.Count > 0 ? NextResults.Dequeue() : new SentryTransportResult(200, null, "{}");
            }
        }
    }
}

public sealed class EventEnrichmentTests
{
    [Fact]
    public void AddsAssembliesForFrameTypes()
    {
        SentryEvent sentryEvent = EventWithFrames(
            SentryStackTraceParser.ParseLine("at ZeepSDK.Tests.EventEnrichmentTests.Run () [0x0] in <x>:0"),
            SentryStackTraceParser.ParseLine("at System.Text.StringBuilder+ChunkEnumerator.MoveNext () [0x0] in <x>:0"),
            SentryStackTraceParser.ParseLine("at Unknown.Namespace.Type.Method () [0x0] in <x>:0"));

        EventEnrichment.AddAssemblies(sentryEvent);

        Dictionary<string, object> assemblies = sentryEvent.Contexts[EventEnrichment.AssembliesContext];
        Assert.Equal(typeof(EventEnrichmentTests).Assembly.GetName().Version.ToString(), assemblies[typeof(EventEnrichmentTests).Assembly.GetName().Name]);
        Assert.Contains(typeof(StringBuilder).Assembly.GetName().Name, assemblies.Keys);
        Assert.Equal(2, assemblies.Count);
    }

    [Fact]
    public void ResolvesGenericTypeFramesToTheirDefinition()
    {
        SentryEvent sentryEvent = EventWithFrames(
            SentryStackTraceParser.ParseLine("at System.Collections.Generic.List`1[T].Add (T item) [0x0] in <x>:0"));
        Dictionary<string, Type> types = new() { ["System.Collections.Generic.List`1"] = typeof(List<>) };

        ModInfo mod = new("com.example.corelib", "CoreLib", "1.0");
        ModInfo culprit = EventEnrichment.FindCulprit(
            sentryEvent,
            assembly => assembly == typeof(List<>).Assembly ? mod : null,
            name => types.TryGetValue(name, out Type type) ? type : null);

        Assert.Equal("System.Collections.Generic.List`1[T]", sentryEvent.Exception.Values[0].StackTrace.Frames[0].Module);
        Assert.Same(mod, culprit);
    }

    [Fact]
    public void LeavesContextOutWhenNothingResolves()
    {
        SentryEvent sentryEvent = EventWithFrames(SentryStackTraceParser.ParseLine("at Nope.Type.M () [0x0] in <x>:0"));

        EventEnrichment.AddAssemblies(sentryEvent, _ => null);

        Assert.False(sentryEvent.Contexts.ContainsKey(EventEnrichment.AssembliesContext));
    }

    [Fact]
    public void CollectsDistinctHarmonyOriginals()
    {
        SentryEvent sentryEvent = EventWithFrames(
            SentryStackTraceParser.ParseLine("at (wrapper dynamic-method) GameManager.DMD<GameManager::Update>(GameManager)"),
            SentryStackTraceParser.ParseLine("at MyMod.Plugin.Update () [0x0] in <x>:0"),
            SentryStackTraceParser.ParseLine("at (wrapper dynamic-method) Race.Track.DMD<Race.Track::Finish>(Race.Track,int)"),
            SentryStackTraceParser.ParseLine("at (wrapper dynamic-method) GameManager.DMD<GameManager::Update>(GameManager)"));

        List<(string TypeName, string MethodName)> originals = EventEnrichment.CollectDmdOriginals(sentryEvent);

        // Frames are oldest first, so the outermost DMD frame comes first.
        Assert.Equal(new List<(string, string)> { ("GameManager", "Update"), ("Race.Track", "Finish") }, originals);
    }

    [Fact]
    public void CulpritIsFirstModFrameFromThrowSiteOfRootCause()
    {
        ModInfo testMod = new("com.example.tests", "Tests", "1.2.3");
        ModInfo otherMod = new("com.example.other", "Other", "9.9.9");
        Dictionary<string, Type> types = new()
        {
            ["Game.Manager"] = typeof(string),          // not a mod
            ["Tests.Feature"] = typeof(EventEnrichmentTests),
            ["Other.Caller"] = typeof(System.Xml.XmlDocument),
        };
        Dictionary<System.Reflection.Assembly, ModInfo> mods = new()
        {
            [typeof(EventEnrichmentTests).Assembly] = testMod,
            [typeof(System.Xml.XmlDocument).Assembly] = otherMod,
        };

        // Outer exception: thrown in Other.Caller. Inner (root cause): Tests.Feature called by Other, threw in the game.
        SentryEvent sentryEvent = new()
        {
            Exception = new SentryExceptionList
            {
                Values =
                [
                    new SentryException { StackTrace = Trace("Other.Caller", "Tests.Feature", "Game.Manager") },
                    new SentryException { StackTrace = Trace("Other.Caller") },
                ],
            },
        };

        ModInfo culprit = EventEnrichment.FindCulprit(
            sentryEvent,
            assembly => mods.TryGetValue(assembly, out ModInfo mod) ? mod : null,
            name => types.TryGetValue(name, out Type type) ? type : null);

        Assert.Same(testMod, culprit);
    }

    [Fact]
    public void AppliesCulpritAsReleaseAndTags()
    {
        SentryEvent sentryEvent = new() { Release = "18.10.2087", Tags = new() { ["release"] = "18.10.2087" } };

        EventEnrichment.ApplyCulprit(sentryEvent, new ModInfo("com.example.mod", "Example", "1.2.3"));

        Assert.Equal("com.example.mod@1.2.3", sentryEvent.Release);
        Assert.Equal("com.example.mod@1.2.3", sentryEvent.Tags["release"]);
        Assert.Equal("com.example.mod", sentryEvent.Tags["mod"]);
        Assert.Equal("Example", sentryEvent.Tags["mod_name"]);
        Assert.Equal("1.2.3", sentryEvent.Tags["mod_version"]);
    }

    [Fact]
    public void KeepsFallbackReleaseWithoutCulprit()
    {
        SentryEvent sentryEvent = EventWithFrames(SentryStackTraceParser.ParseLine("at Game.Manager.Update () [0x0] in <x>:0"));
        sentryEvent.Release = "18.10.2087";
        sentryEvent.Tags["release"] = "18.10.2087";

        ModInfo culprit = EventEnrichment.FindCulprit(sentryEvent, _ => null, _ => typeof(string));
        EventEnrichment.ApplyCulprit(sentryEvent, culprit);

        Assert.Null(culprit);
        Assert.Equal("18.10.2087", sentryEvent.Release);
        Assert.Equal("18.10.2087", sentryEvent.Tags["release"]);
        Assert.False(sentryEvent.Tags.ContainsKey("mod"));
    }

    [Fact]
    public void CulpritReleaseIsSerialized()
    {
        using SentryReporterHarness harness = new();
        harness.Reporter.AddEnricher(e => EventEnrichment.ApplyCulprit(e, new ModInfo("com.example.mod", "Example", "1.2.3")));

        harness.Reporter.CaptureException(new Exception("x"), true, "notify");
        harness.Reporter.ProcessPending();

        Assert.Equal("com.example.mod@1.2.3", (string)harness.Payload["release"]);
        Assert.Equal("com.example.mod@1.2.3", (string)harness.Payload["tags"]["release"]);
    }

    private static SentryStackTrace Trace(params string[] modulesOldestFirst)
    {
        return new SentryStackTrace
        {
            Frames = modulesOldestFirst.Select(m => new SentryStackFrame { Module = m, Function = "M()" }).ToList(),
        };
    }

    private sealed class SentryReporterHarness : ISentryTransport, IDisposable
    {
        public SentryReporterHarness()
        {
            SentryDsn.TryParse("https://key@example.com/1", out SentryDsn dsn);
            Reporter = new SentryReporter(new SentryReporterOptions
            {
                Dsn = dsn,
                Transport = this,
                HasConsent = () => true,
                Release = "18.10.2087",
                StartWorker = false,
            });
            Reporter.SetTag("release", "18.10.2087");
        }

        public SentryReporter Reporter { get; }
        public JObject Payload { get; private set; }

        public SentryTransportResult Send(SentryDsn dsn, byte[] envelope)
        {
            Payload = JObject.Parse(Encoding.UTF8.GetString(envelope).Split('\n')[2]);
            return new SentryTransportResult(200, null, "{}");
        }

        public void Dispose() => Reporter.Dispose();
    }

    private static SentryEvent EventWithFrames(params SentryStackFrame[] frames)
    {
        return new SentryEvent
        {
            Exception = new SentryExceptionList
            {
                Values = [new SentryException { StackTrace = new SentryStackTrace { Frames = frames.ToList() } }],
            },
        };
    }
}

/// <summary>
/// Sends a real event when <c>ZEEPSDK_TEST_SENTRY_DSN</c> is set; does nothing otherwise (CI, local runs).
/// </summary>
public sealed class SentryLiveSendTests
{
    [Fact]
    public void SendsHandledExceptionWithBreadcrumbsWhenDsnIsConfigured()
    {
        string value = Environment.GetEnvironmentVariable("ZEEPSDK_TEST_SENTRY_DSN");
        if (string.IsNullOrWhiteSpace(value))
            return;

        Assert.True(SentryDsn.TryParse(value, out SentryDsn dsn));
        RecordingTransport transport = new(new HttpSentryTransport("zeepsdk/test", TimeSpan.FromSeconds(10)));
        using SentryReporter reporter = new(new SentryReporterOptions
        {
            Dsn = dsn,
            Transport = transport,
            HasConsent = () => true,
            Release = "test",
            Environment = "test",
            SdkVersion = "test",
            StartWorker = false,
        });
        reporter.SetUser(new SentryUser { Id = "0", Username = "zeepsdk-test" });
        reporter.SetTag("release", "test");
        reporter.AddBreadcrumb("first step", "manual");
        reporter.AddBreadcrumb("second step", "manual", data: new Dictionary<string, object> { ["n"] = 2 });

        try
        {
            throw new InvalidOperationException("ZeepSDK live send test", new ArgumentException("inner cause"));
        }
        catch (Exception e)
        {
            Assert.True(reporter.CaptureException(e, true, "notify"));
        }

        reporter.ProcessPending();

        SentryTransportResult result = Assert.Single(transport.Results);
        Assert.Equal(200, result.StatusCode);
        Assert.Contains("\"id\"", result.Body);
    }

    private sealed class RecordingTransport(ISentryTransport inner) : ISentryTransport
    {
        public List<SentryTransportResult> Results { get; } = new();

        public SentryTransportResult Send(SentryDsn dsn, byte[] envelope)
        {
            SentryTransportResult result = inner.Send(dsn, envelope);
            Results.Add(result);
            return result;
        }
    }
}
