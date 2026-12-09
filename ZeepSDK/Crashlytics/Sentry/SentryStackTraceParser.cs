using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace ZeepSDK.Crashlytics.Sentry;

/// <summary>
/// Converts .NET/Mono and Unity stack traces into Sentry frames.
/// </summary>
internal static class SentryStackTraceParser
{
    public const int MaxFrames = 250;

    // Matches both Mono exception traces ("  at Ns.Type.Method (args) [0x00000] in <hash>:0")
    // and Unity log traces ("Ns.Type:Method (args) (at path/File.cs:12)"). Same pattern Bugsnag used.
    private static readonly Regex LineRegex = new(
        @"(?:\s*at\s)?(?<method>(?:\(.*\)\s)?[^()]+)(?<methodargs>\([^()]*?\))(?:\s(?:\[.*\]\s*in\s|\(at\s*\s*)(?<file>.*):(?<linenumber>\d+))?",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(100));

    private static readonly Regex WrapperPrefix = new(@"^\(wrapper [^)]*\)\s*", RegexOptions.Compiled);

    private static readonly string[] FrameworkPrefixes =
    [
        "System.",
        "Microsoft.",
        "Mono.",
        "MonoMod.",
        "UnityEngine.",
        "UnityEditor.",
        "Unity.",
        "TMPro.",
        "HarmonyLib.",
        "BepInEx.",
        "Newtonsoft.",
        "Steamworks.",
        "ZeepSDK.External.",
    ];

    /// <summary>
    /// Parses a textual stack trace (newest frame first, as printed by the runtime) into Sentry frames
    /// ordered oldest first.
    /// </summary>
    public static List<SentryStackFrame> Parse(string stackTrace)
    {
        List<SentryStackFrame> frames = [];
        if (string.IsNullOrEmpty(stackTrace))
            return frames;

        string[] lines = stackTrace.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            // Separators the runtime inserts between rethrown sections.
            string trimmed = line.Trim();
            if (trimmed.StartsWith("---", StringComparison.Ordinal))
                continue;

            frames.Add(ParseLine(trimmed));
        }

        return Finish(frames);
    }

    /// <summary>
    /// Converts runtime stack frames (newest first) into Sentry frames ordered oldest first.
    /// </summary>
    public static List<SentryStackFrame> FromStackFrames(IEnumerable<StackFrame> stackFrames)
    {
        List<SentryStackFrame> frames = [];
        if (stackFrames == null)
            return frames;

        foreach (StackFrame stackFrame in stackFrames)
        {
            if (stackFrame == null)
                continue;

            MethodBase method = stackFrame.GetMethod();
            string raw = method == null ? "<unknown>" : FormatMethod(method);
            SentryStackFrame frame = FromRawMethod(raw);

            string file = stackFrame.GetFileName();
            if (!string.IsNullOrEmpty(file))
                frame.FileName = file;

            int line = stackFrame.GetFileLineNumber();
            if (line > 0)
                frame.LineNumber = line;

            frames.Add(frame);
        }

        return Finish(frames);
    }

    internal static SentryStackFrame ParseLine(string line)
    {
        Match match;
        try
        {
            match = LineRegex.Match(line);
        }
        catch (RegexMatchTimeoutException)
        {
            match = Match.Empty;
        }

        if (!match.Success)
            return new SentryStackFrame { Function = line, RawMethod = line, InApp = false };

        string raw = match.Groups["method"].Value.Trim() + match.Groups["methodargs"].Value;
        SentryStackFrame frame = FromRawMethod(raw);

        string file = match.Groups["file"].Value;
        if (!string.IsNullOrEmpty(file) && !file.StartsWith("<", StringComparison.Ordinal))
            frame.FileName = file;

        if (int.TryParse(match.Groups["linenumber"].Value, out int lineNumber) && lineNumber > 0)
            frame.LineNumber = lineNumber;

        return frame;
    }

    private static SentryStackFrame FromRawMethod(string raw)
    {
        string withoutWrapper = WrapperPrefix.Replace(raw, string.Empty).Trim();

        // Split "Ns.Type.Method(args)" or Unity's "Ns.Type:Method (args)" into module and function,
        // ignoring separators inside generic/DMD angle brackets and the argument list.
        int argsStart = IndexOfTopLevel(withoutWrapper, '(');
        string name = argsStart >= 0 ? withoutWrapper.Substring(0, argsStart).TrimEnd() : withoutWrapper;
        string args = argsStart >= 0 ? withoutWrapper.Substring(argsStart) : string.Empty;

        int separator = LastTopLevelSeparator(name);
        string module = separator > 0 ? name.Substring(0, separator) : null;
        string function = (separator > 0 ? name.Substring(separator + 1) : name) + args;

        return new SentryStackFrame
        {
            Function = function,
            Module = module,
            RawMethod = raw,
            InApp = module != null && !IsFrameworkModule(module),
        };
    }

    private static bool IsFrameworkModule(string module)
    {
        string candidate = module + ".";
        foreach (string prefix in FrameworkPrefixes)
        {
            if (candidate.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static int IndexOfTopLevel(string value, char target)
    {
        int depth = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '<' || c == '[')
                depth++;
            else if ((c == '>' || c == ']') && depth > 0)
                depth--;
            else if (c == target && depth == 0)
                return i;
        }

        return -1;
    }

    private static int LastTopLevelSeparator(string value)
    {
        int depth = 0;
        for (int i = value.Length - 1; i >= 0; i--)
        {
            char c = value[i];
            if (c == '>' || c == ']')
                depth++;
            else if ((c == '<' || c == '[') && depth > 0)
                depth--;
            else if (depth == 0 && (c == '.' || c == ':') && i > 0 && i < value.Length - 1 &&
                     value[i - 1] != '.' && value[i - 1] != ':')
                return i;
        }

        return -1;
    }

    private static List<SentryStackFrame> Finish(List<SentryStackFrame> newestFirst)
    {
        newestFirst.Reverse();
        if (newestFirst.Count > MaxFrames)
        {
            // Keep the frames closest to the throw site.
            newestFirst.RemoveRange(0, newestFirst.Count - MaxFrames);
        }

        return newestFirst;
    }

    private static string FormatMethod(MethodBase method)
    {
        StringBuilder builder = new();
        if (method.DeclaringType != null)
            builder.Append(method.DeclaringType.FullName).Append('.');

        builder.Append(method.Name).Append('(');
        try
        {
            builder.Append(string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name)));
        }
        catch
        {
            // Dynamic methods can throw when asked for their parameters.
        }

        builder.Append(')');
        return builder.ToString();
    }
}
