using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using BepInEx.Logging;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.Utilities;

namespace ZeepSDK.Settings;

/// <summary>
/// Everything one plugin has customised about its page in the mod settings window: entry labels,
/// per-entry drawers, the tab layout and a custom drawers provider. Nothing is resolved when it is
/// registered; <see cref="BuildDrawers"/> resolves it all against the plugin's config entries at that moment.
/// </summary>
internal sealed class ModSettingsProfile
{
    private static readonly ManualLogSource Logger = LoggerFactory.GetLogger(typeof(ModSettingsProfile));

    private sealed class EntryCustomization
    {
        public ConfigEntryBase Entry;
        public string Label;
        public Func<ConfigEntryBase, string, IZeepSettingsDrawer> DrawerFactory;
        public bool WarnedForeign;

        public bool IsEmpty => Label == null && DrawerFactory == null;
    }

    private readonly Dictionary<ConfigDefinition, EntryCustomization> _customizations = new();
    private readonly Action<Exception> _reportError;
    private Action<ModSettingsTabsBuilder> _configureTabs;
    private Func<ModSettingsBuild, IEnumerable<IZeepSettingsDrawer>> _drawersProvider;

    public ModSettingsProfile(string pluginGuid, ModSettingsTypeDrawers typeDrawers, Action<Exception> reportError = null)
    {
        PluginGuid = pluginGuid ?? throw new ArgumentNullException(nameof(pluginGuid));
        TypeDrawers = typeDrawers ?? throw new ArgumentNullException(nameof(typeDrawers));
        _reportError = reportError;
    }

    public string PluginGuid { get; }

    /// <summary>
    /// Type drawers shared with every other profile. Consulted after per-entry drawers.
    /// </summary>
    public ModSettingsTypeDrawers TypeDrawers { get; }

    internal Action<ModSettingsTabsBuilder> TabsConfiguration => _configureTabs;

    /// <summary>
    /// Sets the display label of <paramref name="entry"/>. A null label restores the config key.
    /// </summary>
    /// <param name="entry">The config entry to label.</param>
    /// <param name="label">The label to show.</param>
    /// <param name="pluginEntries">
    /// The plugin's config entries when they are known, used to reject entries of another plugin.
    /// When null the check happens when the drawers are built.
    /// </param>
    /// <returns><see langword="false"/> when the entry was rejected.</returns>
    public bool SetLabel(ConfigEntryBase entry, string label, IEnumerable<ConfigEntryBase> pluginEntries)
    {
        if (!CheckBelongs(entry, pluginEntries))
            return false;

        Customize(entry, c => c.Label = label);
        return true;
    }

    public bool ClearLabel(ConfigEntryBase entry, IEnumerable<ConfigEntryBase> pluginEntries)
        => SetLabel(entry, null, pluginEntries);

    /// <summary>
    /// Sets the drawer factory used for <paramref name="entry"/>. It takes precedence over type drawers.
    /// A null factory restores the default resolution.
    /// </summary>
    /// <returns><see langword="false"/> when the entry was rejected.</returns>
    public bool SetEntryDrawer(
        ConfigEntryBase entry,
        Func<ConfigEntryBase, string, IZeepSettingsDrawer> factory,
        IEnumerable<ConfigEntryBase> pluginEntries)
    {
        if (!CheckBelongs(entry, pluginEntries))
            return false;

        Customize(entry, c => c.DrawerFactory = factory);
        return true;
    }

    public bool ClearEntryDrawer(ConfigEntryBase entry, IEnumerable<ConfigEntryBase> pluginEntries)
        => SetEntryDrawer(entry, null, pluginEntries);

    /// <summary>
    /// Stores the tab layout callback. It runs each time the drawers are built, so it may reference
    /// sections and entries that are bound after this call.
    /// </summary>
    public void ConfigureTabs(Action<ModSettingsTabsBuilder> configure)
        => _configureTabs = configure ?? throw new ArgumentNullException(nameof(configure));

    public void ClearTabs() => _configureTabs = null;

    /// <summary>
    /// Replaces the default layout with a custom provider. A null provider restores the default layout.
    /// </summary>
    public void SetDrawersProvider(Func<ModSettingsBuild, IEnumerable<IZeepSettingsDrawer>> provider)
        => _drawersProvider = provider;

    /// <summary>
    /// Starts resolving this profile against the plugin's current config entries.
    /// </summary>
    public ModSettingsBuild BeginBuild(IEnumerable<ConfigEntryBase> pluginEntries, IModSettingsDrawerKit kit)
        => new(this, pluginEntries ?? [], kit);

    /// <summary>
    /// Builds the drawers shown when this plugin is selected: the custom provider's when one is set
    /// and it succeeds, otherwise the default layout.
    /// </summary>
    public IReadOnlyList<IZeepSettingsDrawer> BuildDrawers(IEnumerable<ConfigEntryBase> pluginEntries, IModSettingsDrawerKit kit)
    {
        List<ConfigEntryBase> entries = (pluginEntries ?? []).Where(e => e != null).ToList();

        if (_drawersProvider != null)
        {
            try
            {
                IEnumerable<IZeepSettingsDrawer> drawers = _drawersProvider(BeginBuild(entries, kit));
                return drawers == null ? [] : drawers.Where(d => d != null).ToList();
            }
            catch (Exception ex)
            {
                ReportError($"The mod settings drawers provider of '{PluginGuid}' failed; using the default layout.", ex);
            }
        }

        return BeginBuild(entries, kit).CreateDefaultDrawers();
    }

    internal string GetLabel(ConfigEntryBase entry)
        => TryGetCustomization(entry, out EntryCustomization c) ? c.Label : null;

    internal Func<ConfigEntryBase, string, IZeepSettingsDrawer> GetEntryDrawer(ConfigEntryBase entry)
        => TryGetCustomization(entry, out EntryCustomization c) ? c.DrawerFactory : null;

    internal void ReportError(string message, Exception exception)
    {
        Logger.LogError($"{message} {exception}");
        try
        {
            _reportError?.Invoke(exception);
        }
        catch
        {
            // Reporting must never break the settings window.
        }
    }

    internal void Warn(string message) => Logger.LogWarning(message);

    private bool TryGetCustomization(ConfigEntryBase entry, out EntryCustomization customization)
    {
        if (!_customizations.TryGetValue(entry.Definition, out customization))
            return false;

        if (ReferenceEquals(customization.Entry, entry))
            return true;

        // Registered with an entry that has this plugin's section and key but is not this plugin's entry.
        if (!customization.WarnedForeign)
        {
            customization.WarnedForeign = true;
            Warn($"Config entry '{entry.Definition.Section}.{entry.Definition.Key}' customised for plugin '{PluginGuid}' does not belong to it. The customisation is ignored.");
        }

        customization = null;
        return false;
    }

    private void Customize(ConfigEntryBase entry, Action<EntryCustomization> apply)
    {
        if (!_customizations.TryGetValue(entry.Definition, out EntryCustomization customization) ||
            !ReferenceEquals(customization.Entry, entry))
        {
            customization = new EntryCustomization { Entry = entry };
        }

        apply(customization);

        if (customization.IsEmpty)
            _customizations.Remove(entry.Definition);
        else
            _customizations[entry.Definition] = customization;
    }

    private bool CheckBelongs(ConfigEntryBase entry, IEnumerable<ConfigEntryBase> pluginEntries)
    {
        if (entry == null)
            throw new ArgumentNullException(nameof(entry));

        if (pluginEntries == null || pluginEntries.Any(e => ReferenceEquals(e, entry)))
            return true;

        Warn($"Config entry '{entry.Definition.Section}.{entry.Definition.Key}' does not belong to plugin '{PluginGuid}'. Registration was skipped.");
        return false;
    }
}
