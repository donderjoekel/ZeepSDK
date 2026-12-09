using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;

namespace ZeepSDK.Crashlytics.Sentry;

/// <summary>
/// Derives extra context from the stack frames of an event.
/// </summary>
internal static class EventEnrichment
{
    public const string AssembliesContext = "assemblies";
    public const string HarmonyContext = "harmony";

    private static readonly Regex DmdPattern = new(
        @"DMD<(?<type>[^:>]+)::(?<method>[^>(]+)",
        RegexOptions.Compiled);

    private static readonly Regex GenericArguments = new(@"\[[^\[\]]*\]", RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, Type> TypeCache = new(StringComparer.Ordinal);

    public static IEnumerable<SentryStackFrame> Frames(SentryEvent sentryEvent)
    {
        if (sentryEvent?.Exception?.Values == null)
            yield break;

        foreach (SentryException exception in sentryEvent.Exception.Values)
        {
            if (exception?.StackTrace?.Frames == null)
                continue;

            foreach (SentryStackFrame frame in exception.StackTrace.Frames)
            {
                if (frame != null)
                    yield return frame;
            }
        }
    }

    /// <summary>
    /// Adds an <c>assemblies</c> context with the name and version of every assembly that declares a type
    /// seen in the stack frames.
    /// </summary>
    public static void AddAssemblies(SentryEvent sentryEvent, Func<string, Type> resolveType = null)
    {
        resolveType ??= ResolveLoadedType;
        Dictionary<string, object> assemblies = new(StringComparer.Ordinal);

        foreach (SentryStackFrame frame in Frames(sentryEvent))
        {
            Type type = ResolveFrameType(frame.Module, resolveType);
            if (type == null)
                continue;

            AssemblyName name = type.Assembly.GetName();
            assemblies[name.Name] = name.Version?.ToString();
        }

        if (assemblies.Count > 0)
            sentryEvent.Contexts[AssembliesContext] = assemblies;
    }

    /// <summary>
    /// Finds the originals of Harmony-patched methods from <c>DMD&lt;Type::Method&gt;</c> frames, in order of
    /// appearance and without duplicates.
    /// </summary>
    public static List<(string TypeName, string MethodName)> CollectDmdOriginals(SentryEvent sentryEvent)
    {
        List<(string TypeName, string MethodName)> originals = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (SentryStackFrame frame in Frames(sentryEvent))
        {
            string method = frame.RawMethod;
            if (string.IsNullOrEmpty(method) || !method.Contains("DMD<"))
                continue;

            Match match = DmdPattern.Match(method);
            if (!match.Success)
                continue;

            string typeName = match.Groups["type"].Value.Trim();
            string methodName = match.Groups["method"].Value.Trim();
            if (typeName.Length == 0 || methodName.Length == 0)
                continue;

            if (seen.Add(typeName + "::" + methodName))
                originals.Add((typeName, methodName));
        }

        return originals;
    }

    /// <summary>
    /// Finds the mod the error most likely came from: starting with the innermost exception (the root cause)
    /// and walking from the throw site outwards, the first frame whose type lives in a mod's assembly wins.
    /// Returns null when no frame belongs to a mod.
    /// </summary>
    public static ModInfo FindCulprit(
        SentryEvent sentryEvent,
        Func<Assembly, ModInfo> modForAssembly,
        Func<string, Type> resolveType = null)
    {
        if (modForAssembly == null || sentryEvent?.Exception?.Values == null)
            return null;

        resolveType ??= ResolveLoadedType;

        // Values are innermost first; frames are oldest first, so walk each list backwards.
        foreach (SentryException exception in sentryEvent.Exception.Values)
        {
            List<SentryStackFrame> frames = exception?.StackTrace?.Frames;
            if (frames == null)
                continue;

            for (int i = frames.Count - 1; i >= 0; i--)
            {
                Type type = ResolveFrameType(frames[i]?.Module, resolveType);
                if (type == null)
                    continue;

                ModInfo mod = modForAssembly(type.Assembly);
                if (mod != null)
                    return mod;
            }
        }

        return null;
    }

    /// <summary>
    /// Uses the culprit mod's version as the release (<c>&lt;guid&gt;@&lt;version&gt;</c>) and tags the event
    /// with it. Leaves the event untouched, keeping the fallback release, when there is no culprit.
    /// </summary>
    public static void ApplyCulprit(SentryEvent sentryEvent, ModInfo mod)
    {
        if (sentryEvent == null || mod == null || string.IsNullOrEmpty(mod.Guid))
            return;

        string release = string.IsNullOrEmpty(mod.Version) ? mod.Guid : $"{mod.Guid}@{mod.Version}";
        sentryEvent.Release = release;
        sentryEvent.Tags ??= new Dictionary<string, string>();
        sentryEvent.Tags["release"] = release;
        sentryEvent.Tags["mod"] = mod.Guid;
        if (!string.IsNullOrEmpty(mod.Name))
            sentryEvent.Tags["mod_name"] = mod.Name;
        if (!string.IsNullOrEmpty(mod.Version))
            sentryEvent.Tags["mod_version"] = mod.Version;
    }

    private static Type ResolveFrameType(string module, Func<string, Type> resolveType)
    {
        if (string.IsNullOrEmpty(module))
            return null;

        // Drop generic argument lists such as "[T]" so "Ns.Type`1" can be looked up.
        string candidate = GenericArguments.Replace(module, string.Empty);
        while (!string.IsNullOrEmpty(candidate))
        {
            Type type = resolveType(candidate);
            if (type != null)
                return type;

            // Walk outwards: "Ns.Outer+Inner" -> "Ns.Outer" -> "Ns".
            int index = candidate.LastIndexOfAny(['.', '+']);
            if (index <= 0)
                return null;

            candidate = candidate.Substring(0, index);
        }

        return null;
    }

    /// <summary>
    /// Finds a type by full name across every loaded assembly, without logging when it is missing.
    /// </summary>
    internal static Type ResolveLoadedType(string fullName)
    {
        if (string.IsNullOrEmpty(fullName))
            return null;

        return TypeCache.GetOrAdd(fullName, name =>
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type type = assembly.GetType(name, false);
                    if (type != null)
                        return type;
                }
                catch
                {
                    // Dynamic or broken assemblies can throw; skip them.
                }
            }

            return null;
        });
    }
}

/// <summary>
/// A loaded mod, as far as crash reports care.
/// </summary>
internal sealed class ModInfo
{
    public ModInfo(string guid, string name, string version)
    {
        Guid = guid;
        Name = name;
        Version = version;
    }

    public string Guid { get; }
    public string Name { get; }
    public string Version { get; }
}
