using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using ZeepSDK.Crashlytics.Sentry;

namespace ZeepSDK.Crashlytics;

internal static class HarmonyPatchMetadata
{
    private const int MaxOriginalsPerEvent = 3;

    public static void Enrich(SentryEvent sentryEvent)
    {
        try
        {
            List<(string TypeName, string MethodName)> originals = EventEnrichment.CollectDmdOriginals(sentryEvent);
            if (originals.Count == 0)
                return;

            Dictionary<string, object> metadata = new();
            int index = 0;

            foreach ((string typeName, string methodName) in originals)
            {
                if (!TryAddPatchMetadata(metadata, index, typeName, methodName))
                    continue;

                index++;
                if (index >= MaxOriginalsPerEvent)
                    break;
            }

            if (metadata.Count > 0)
                sentryEvent.Contexts[EventEnrichment.HarmonyContext] = metadata;
        }
        catch
        {
            // Never break crash report delivery because of enrichment failures.
        }
    }

    private static bool TryAddPatchMetadata(
        Dictionary<string, object> metadata,
        int index,
        string typeName,
        string methodName)
    {
        Type type = AccessTools.TypeByName(typeName);
        if (type == null)
            return false;

        MethodBase original = AccessTools.DeclaredMethod(type, methodName)
                              ?? AccessTools.Method(type, methodName);
        if (original == null)
            return false;

        Patches patches = Harmony.GetPatchInfo(original);
        if (patches == null)
            return false;

        string prefix = index.ToString();
        metadata[$"{prefix}.original"] = $"{type.FullName}.{original.Name}";
        metadata[$"{prefix}.owners"] = string.Join(", ", patches.Owners);

        AddPatchEntries(metadata, prefix, "prefix", patches.Prefixes);
        AddPatchEntries(metadata, prefix, "postfix", patches.Postfixes);
        AddPatchEntries(metadata, prefix, "transpiler", patches.Transpilers);
        AddPatchEntries(metadata, prefix, "finalizer", patches.Finalizers);

        return true;
    }

    private static void AddPatchEntries(
        Dictionary<string, object> metadata,
        string originalPrefix,
        string kind,
        IEnumerable<Patch> patches)
    {
        int i = 0;
        foreach (Patch patch in patches)
        {
            metadata[$"{originalPrefix}.{kind}:{i}"] = FormatPatch(patch);
            i++;
        }
    }

    private static string FormatPatch(Patch patch)
    {
        MethodInfo patchMethod = patch.PatchMethod;
        Assembly assembly = patchMethod?.DeclaringType?.Assembly;
        string assemblyName = assembly?.GetName().Name ?? "unknown";
        string patchMethodName = patchMethod != null
            ? $"{patchMethod.DeclaringType?.FullName}.{patchMethod.Name}"
            : "unknown";

        PluginInfo plugin = FindPlugin(assembly);
        string pluginPart = plugin != null
            ? $"{plugin.Metadata.Name} ({plugin.Metadata.GUID}) v{plugin.Metadata.Version}"
            : "no matching plugin";

        return $"{patch.owner} | {pluginPart} | {assemblyName} | {patchMethodName}";
    }

    private static PluginInfo FindPlugin(Assembly assembly)
    {
        if (assembly == null)
            return null;

        return Chainloader.PluginInfos.Values.FirstOrDefault(plugin =>
            plugin.Instance != null && plugin.Instance.GetType().Assembly == assembly);
    }
}
