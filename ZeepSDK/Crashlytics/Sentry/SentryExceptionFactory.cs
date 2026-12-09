using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;

namespace ZeepSDK.Crashlytics.Sentry;

/// <summary>
/// Builds Sentry exception values from exceptions and Unity exception log messages.
/// </summary>
internal static class SentryExceptionFactory
{
    public const int MaxChainedExceptions = 10;
    public const int MaxValueLength = 10000;

    private static readonly Regex ConditionPattern = new(@"^(?<type>\S+):\s+(?<message>.*)", RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>
    /// Converts an exception and its causes, innermost first as Sentry expects.
    /// </summary>
    /// <param name="exception">The exception to convert.</param>
    /// <param name="mechanism">How the exception was captured; attached to the outermost value.</param>
    /// <param name="fallbackFrames">
    /// Frames for the outermost exception when it was never thrown and so has no stack trace.
    /// </param>
    public static List<SentryException> FromException(
        Exception exception,
        SentryMechanism mechanism,
        IEnumerable<StackFrame> fallbackFrames = null)
    {
        List<SentryException> outermostFirst = [];
        if (exception == null)
            return outermostFirst;

        foreach (Exception current in Flatten(exception))
        {
            List<SentryStackFrame> frames = SentryStackTraceParser.Parse(SafeStackTrace(current));
            if (frames.Count == 0 && ReferenceEquals(current, exception) && fallbackFrames != null)
                frames = SentryStackTraceParser.FromStackFrames(fallbackFrames);

            Type type = current.GetType();
            outermostFirst.Add(new SentryException
            {
                Type = type.Name,
                Module = type.Namespace,
                Value = Truncate(SafeMessage(current)),
                StackTrace = frames.Count > 0 ? new SentryStackTrace { Frames = frames } : null,
            });

            if (outermostFirst.Count >= MaxChainedExceptions)
                break;
        }

        outermostFirst[0].Mechanism = mechanism;
        outermostFirst.Reverse();
        return outermostFirst;
    }

    /// <summary>
    /// Converts a Unity exception log message ("Type: message" plus a Unity-formatted stack trace).
    /// </summary>
    public static SentryException FromUnityLog(string condition, string stackTrace, SentryMechanism mechanism)
    {
        condition ??= string.Empty;
        string typeName;
        string message;

        Match match = ConditionPattern.Match(condition);
        if (match.Success)
        {
            typeName = match.Groups["type"].Value.TrimEnd(':');
            message = match.Groups["message"].Value.Trim();
        }
        else
        {
            typeName = condition.Length > 0 && condition.IndexOf(' ') < 0 ? condition.TrimEnd(':') : "UnityLogException";
            message = typeName == "UnityLogException" ? condition : string.Empty;
        }

        string module = null;
        int lastDot = typeName.LastIndexOf('.');
        if (lastDot > 0 && lastDot < typeName.Length - 1)
        {
            module = typeName.Substring(0, lastDot);
            typeName = typeName.Substring(lastDot + 1);
        }

        List<SentryStackFrame> frames = SentryStackTraceParser.Parse(stackTrace);
        return new SentryException
        {
            Type = typeName,
            Module = module,
            Value = Truncate(message),
            StackTrace = frames.Count > 0 ? new SentryStackTrace { Frames = frames } : null,
            Mechanism = mechanism,
        };
    }

    internal static string Truncate(string value)
    {
        if (value == null || value.Length <= MaxValueLength)
            return value;

        return value.Substring(0, MaxValueLength) + "…";
    }

    private static IEnumerable<Exception> Flatten(Exception root)
    {
        HashSet<Exception> seen = new(ReferenceEqualityComparer.Instance);
        Stack<Exception> pending = new();
        pending.Push(root);

        while (pending.Count > 0)
        {
            Exception current = pending.Pop();
            if (current == null || !seen.Add(current))
                continue;

            yield return current;

            switch (current)
            {
                case AggregateException aggregate:
                    for (int i = aggregate.InnerExceptions.Count - 1; i >= 0; i--)
                        pending.Push(aggregate.InnerExceptions[i]);
                    break;
                case ReflectionTypeLoadException typeLoad when typeLoad.LoaderExceptions != null:
                    for (int i = typeLoad.LoaderExceptions.Length - 1; i >= 0; i--)
                        pending.Push(typeLoad.LoaderExceptions[i]);
                    break;
                default:
                    pending.Push(current.InnerException);
                    break;
            }
        }
    }

    private static string SafeStackTrace(Exception exception)
    {
        try
        {
            return exception.StackTrace;
        }
        catch
        {
            return null;
        }
    }

    private static string SafeMessage(Exception exception)
    {
        try
        {
            return exception.Message;
        }
        catch
        {
            return string.Empty;
        }
    }

    private sealed class ReferenceEqualityComparer : IEqualityComparer<Exception>
    {
        public static readonly ReferenceEqualityComparer Instance = new();

        public bool Equals(Exception x, Exception y) => ReferenceEquals(x, y);

        public int GetHashCode(Exception obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
