using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using ZeepSDK.Crashlytics;
using ZeepSDK.Settings.Drawers;

namespace ZeepSDK.Settings;

/// <summary>
/// Holds the <see cref="ModSettingsProfile"/> of each plugin and the type drawers they share.
/// </summary>
internal static class ModSettingsProfiles
{
    private static readonly Dictionary<string, ModSettingsProfile> Profiles = new(StringComparer.Ordinal);

    public static ModSettingsTypeDrawers TypeDrawers { get; } = new();

    public static ModSettingsProfile Get(string pluginGuid)
    {
        if (pluginGuid == null)
            throw new ArgumentNullException(nameof(pluginGuid));

        if (!Profiles.TryGetValue(pluginGuid, out ModSettingsProfile profile))
            Profiles[pluginGuid] = profile = new ModSettingsProfile(pluginGuid, TypeDrawers, CrashlyticsApi.Notify);

        return profile;
    }

    /// <summary>
    /// Builds the drawers shown when <paramref name="plugin"/> is selected in the settings window.
    /// </summary>
    public static IReadOnlyList<IZeepSettingsDrawer> BuildDrawers(PluginInfo plugin)
    {
        if (plugin?.Metadata == null)
            return [];

        return Get(plugin.Metadata.GUID).BuildDrawers(GetConfigEntries(plugin), ImuiModSettingsDrawerKit.Instance);
    }

    /// <summary>
    /// The plugin's config entries, or null when its instance or config does not exist yet.
    /// </summary>
    public static IReadOnlyList<ConfigEntryBase> GetConfigEntries(PluginInfo plugin)
    {
        if (plugin == null || plugin.Instance == null)
            return null;

        return GetConfigEntries(plugin.Instance);
    }

    /// <inheritdoc cref="GetConfigEntries(PluginInfo)"/>
    public static IReadOnlyList<ConfigEntryBase> GetConfigEntries(BaseUnityPlugin plugin)
    {
        if (plugin == null || plugin.Config == null)
            return null;

        return plugin.Config.Select(pair => pair.Value).ToList();
    }

    /// <summary>
    /// The config entries of the plugin with <paramref name="pluginGuid"/>, or null when they are not available yet.
    /// </summary>
    public static IReadOnlyList<ConfigEntryBase> GetConfigEntries(string pluginGuid)
    {
        if (pluginGuid == null || !Chainloader.PluginInfos.TryGetValue(pluginGuid, out PluginInfo plugin))
            return null;

        return GetConfigEntries(plugin);
    }

    public static PluginInfo FindPlugin(string pluginGuid)
        => pluginGuid != null && Chainloader.PluginInfos.TryGetValue(pluginGuid, out PluginInfo plugin) ? plugin : null;
}
