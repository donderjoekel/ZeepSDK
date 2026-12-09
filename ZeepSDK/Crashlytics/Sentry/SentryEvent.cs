using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace ZeepSDK.Crashlytics.Sentry;

/// <summary>
/// The subset of the Sentry event payload that ZeepSDK sends.
/// See https://develop.sentry.dev/sdk/data-model/event-payloads/.
/// </summary>
internal sealed class SentryEvent
{
    [JsonProperty("event_id")] public string EventId { get; set; }
    [JsonProperty("timestamp")] public DateTimeOffset Timestamp { get; set; }
    [JsonProperty("platform")] public string Platform { get; set; } = "csharp";
    [JsonProperty("level")] public string Level { get; set; } = SentryLevel.Error;
    [JsonProperty("logger")] public string Logger { get; set; }
    [JsonProperty("release")] public string Release { get; set; }
    [JsonProperty("environment")] public string Environment { get; set; }
    [JsonProperty("exception")] public SentryExceptionList Exception { get; set; }
    [JsonProperty("breadcrumbs")] public SentryBreadcrumbList Breadcrumbs { get; set; }
    [JsonProperty("user")] public SentryUser User { get; set; }
    [JsonProperty("tags")] public Dictionary<string, string> Tags { get; set; } = new();

    [JsonProperty("contexts")]
    public Dictionary<string, Dictionary<string, object>> Contexts { get; set; } = new();

    [JsonProperty("extra")] public Dictionary<string, object> Extra { get; set; }

    [JsonProperty("sdk")] public SentrySdkInfo Sdk { get; set; }
}

internal static class SentryLevel
{
    public const string Fatal = "fatal";
    public const string Error = "error";
    public const string Warning = "warning";
    public const string Info = "info";
    public const string Debug = "debug";
}

internal sealed class SentrySdkInfo
{
    [JsonProperty("name")] public string Name { get; set; }
    [JsonProperty("version")] public string Version { get; set; }
}

internal sealed class SentryExceptionList
{
    /// <summary>
    /// Chained exceptions, oldest (innermost cause) first, the outermost exception last.
    /// </summary>
    [JsonProperty("values")] public List<SentryException> Values { get; set; } = new();
}

internal sealed class SentryException
{
    [JsonProperty("type")] public string Type { get; set; }
    [JsonProperty("value")] public string Value { get; set; }
    [JsonProperty("module")] public string Module { get; set; }
    [JsonProperty("stacktrace")] public SentryStackTrace StackTrace { get; set; }
    [JsonProperty("mechanism")] public SentryMechanism Mechanism { get; set; }
}

internal sealed class SentryMechanism
{
    [JsonProperty("type")] public string Type { get; set; }
    [JsonProperty("handled")] public bool Handled { get; set; }
}

internal sealed class SentryStackTrace
{
    /// <summary>
    /// Frames ordered oldest call first, the frame that threw last.
    /// </summary>
    [JsonProperty("frames")] public List<SentryStackFrame> Frames { get; set; } = new();
}

internal sealed class SentryStackFrame
{
    [JsonProperty("function")] public string Function { get; set; }
    [JsonProperty("module")] public string Module { get; set; }
    [JsonProperty("filename")] public string FileName { get; set; }
    [JsonProperty("lineno")] public int? LineNumber { get; set; }
    [JsonProperty("in_app")] public bool? InApp { get; set; }

    /// <summary>
    /// The method as it appeared in the original trace, e.g. <c>Namespace.Type.Method(args)</c>.
    /// Used for enrichment and never sent.
    /// </summary>
    [JsonIgnore] public string RawMethod { get; set; }
}

internal sealed class SentryBreadcrumbList
{
    [JsonProperty("values")] public List<SentryBreadcrumb> Values { get; set; } = new();
}

internal sealed class SentryBreadcrumb
{
    [JsonProperty("timestamp")] public DateTimeOffset Timestamp { get; set; }
    [JsonProperty("type")] public string Type { get; set; } = "default";
    [JsonProperty("category")] public string Category { get; set; }
    [JsonProperty("message")] public string Message { get; set; }
    [JsonProperty("level")] public string Level { get; set; } = SentryLevel.Info;
    [JsonProperty("data")] public Dictionary<string, object> Data { get; set; }
}

internal sealed class SentryUser
{
    [JsonProperty("id")] public string Id { get; set; }
    [JsonProperty("username")] public string Username { get; set; }
}
