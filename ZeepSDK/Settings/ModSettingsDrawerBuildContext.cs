using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using ZeepSDK.Settings.Drawers;

namespace ZeepSDK.Settings;

/// <summary>
/// Context passed to mod settings drawer providers when building a drawer list.
/// </summary>
public sealed class ModSettingsDrawerBuildContext
{
    private readonly ModSettingsBuild _build;

    /// <summary>
    /// The plugin whose settings are being drawn.
    /// </summary>
    public PluginInfo Plugin { get; }

    /// <summary>
    /// The plugin's config entries grouped by section name.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ConfigEntryBase>> EntriesBySection => _build.EntriesBySection;

    internal ModSettingsDrawerBuildContext(PluginInfo plugin, ModSettingsBuild build)
    {
        Plugin = plugin;
        _build = build ?? throw new ArgumentNullException(nameof(build));
    }

    /// <summary>
    /// Creates the default drawer list for this plugin's config entries.
    /// </summary>
    /// <returns>A sequence of drawers that render the plugin's config entries using the default layout.</returns>
    public IEnumerable<IZeepSettingsDrawer> CreateDefaultDrawers() => _build.CreateDefaultDrawers();

    /// <summary>
    /// Creates the default drawers for a single BepInEx config section.
    /// </summary>
    /// <param name="section">The BepInEx section name.</param>
    /// <returns>Drawers for the section header, entries, separators, and trailing spacing.</returns>
    public IEnumerable<IZeepSettingsDrawer> CreateSectionDrawers(string section) => _build.CreateSectionDrawers(section);

    /// <summary>
    /// Creates flat section drawers for sections not assigned to a configured tab layout.
    /// </summary>
    /// <param name="excludeTabbedSections">
    /// When <see langword="true"/>, sections and entries placed in tabs configured via
    /// <see cref="SettingsApi.ConfigureModSettingsTabs(BaseUnityPlugin, Action{ModSettingsTabsBuilder})"/> are omitted.
    /// Tabs created with <see cref="CreateTabbedSectionsDrawer"/> are not taken into account.
    /// </param>
    /// <returns>Flat section drawers for the remaining sections.</returns>
    public IEnumerable<IZeepSettingsDrawer> CreateFlatSectionDrawers(bool excludeTabbedSections)
        => _build.CreateFlatSectionDrawers(excludeTabbedSections);

    /// <summary>
    /// Creates a tabbed settings drawer from a tab configuration callback.
    /// </summary>
    /// <param name="configure">Builds the tab layout.</param>
    /// <returns>A drawer that renders the configured tabs.</returns>
    public ZeepSettingsTabbedSectionsDrawer CreateTabbedSectionsDrawer(Action<ModSettingsTabsBuilder> configure)
        => new(_build.CreateTabContents(configure));
}
