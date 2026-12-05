using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using ZeepSDK.Crashlytics;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.Settings.Layout;
using ZeepSDK.Utilities;

namespace ZeepSDK.Settings;

/// <summary>
/// Context passed to mod settings drawer providers when building a drawer list.
/// </summary>
public sealed class ModSettingsDrawerBuildContext
{
    private static readonly ManualLogSource Logger = LoggerFactory.GetLogger(typeof(ModSettingsDrawerBuildContext));

    private ModSettingsLayout _layout;

    /// <summary>
    /// The plugin whose settings are being drawn.
    /// </summary>
    public PluginInfo Plugin { get; }

    /// <summary>
    /// The plugin's config entries grouped by section name.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ConfigEntryBase>> EntriesBySection { get; }

    internal ModSettingsDrawerBuildContext(PluginInfo plugin)
    {
        Plugin = plugin;
        EntriesBySection = ModSettingsLayoutRegistry.Shared.GroupEntries(plugin.Metadata.GUID, GetEntries(plugin));
    }

    /// <summary>
    /// Resolves the plugin's layout from its current config entries and every registered customisation.
    /// </summary>
    internal static ModSettingsLayout BuildDefaultLayout(PluginInfo plugin)
    {
        var layout = ModSettingsLayoutRegistry.Shared.Build(plugin.Metadata.GUID, GetEntries(plugin));
        Report(layout, plugin.Metadata.GUID);
        return layout;
    }

    private ModSettingsLayout DefaultLayout => _layout ??= BuildDefaultLayout(Plugin);

    internal static IEnumerable<ConfigEntryBase> GetEntries(PluginInfo plugin)
        => plugin.Instance.Config.Select(pair => pair.Value);

    /// <summary>
    /// Creates the default drawer list for this plugin's config entries.
    /// </summary>
    /// <returns>A sequence of drawers that render the plugin's config entries using the default layout.</returns>
    public IEnumerable<IZeepSettingsDrawer> CreateDefaultDrawers()
        => ZeepSettingsLayoutRenderer.Render(DefaultLayout);

    /// <summary>
    /// Creates the default drawers for a single BepInEx config section.
    /// </summary>
    /// <param name="section">The BepInEx section name.</param>
    /// <returns>Drawers for the section header, entries, separators, and trailing spacing.</returns>
    public IEnumerable<IZeepSettingsDrawer> CreateSectionDrawers(string section)
    {
        return DefaultLayout.TryGetSection(section, out var layoutSection)
            ? ZeepSettingsLayoutRenderer.RenderSection(layoutSection)
            : [];
    }

    /// <summary>
    /// Creates flat section drawers for sections not assigned to a configured tab layout.
    /// </summary>
    /// <param name="excludeTabbedSections">
    /// When <see langword="true"/>, sections assigned via
    /// <see cref="SettingsApi.ConfigureModSettingsTabs(BaseUnityPlugin, Action{ModSettingsTabsBuilder})"/> are omitted.
    /// </param>
    /// <returns>Flat section drawers for the remaining sections.</returns>
    public IEnumerable<IZeepSettingsDrawer> CreateFlatSectionDrawers(bool excludeTabbedSections)
        => ZeepSettingsLayoutRenderer.RenderSections(excludeTabbedSections ? DefaultLayout.FlatSections : DefaultLayout.Sections);

    /// <summary>
    /// Creates a tabbed settings drawer from a tab configuration callback.
    /// </summary>
    /// <param name="configure">Builds the tab layout.</param>
    /// <returns>A drawer that renders the configured tabs.</returns>
    public ZeepSettingsTabbedSectionsDrawer CreateTabbedSectionsDrawer(Action<ModSettingsTabsBuilder> configure)
    {
        if (configure == null)
            throw new ArgumentNullException(nameof(configure));

        var layout = ModSettingsLayoutRegistry.Shared.Build(Plugin.Metadata.GUID, GetEntries(Plugin), configure);
        Report(layout, Plugin.Metadata.GUID);
        return ZeepSettingsLayoutRenderer.RenderTabs(layout.Tabs);
    }

    private static void Report(ModSettingsLayout layout, string pluginGuid)
    {
        foreach (string warning in layout.Warnings)
            Logger.LogWarning(warning);

        if (layout.TabSpecError == null)
            return;

        Logger.LogError($"Failed to configure mod settings tabs for '{pluginGuid}': {layout.TabSpecError}");
        CrashlyticsApi.Notify(layout.TabSpecError);
    }
}
