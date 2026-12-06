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
/// The tab layout callback is the exception: its result is kept until the plugin's config entries change.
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

    // Keyed by section and key, then by entry identity: until the plugin's entries are known, an entry of another
    // plugin with the same section and key can be registered, and it must not replace or clear this plugin's own.
    private readonly Dictionary<ConfigDefinition, List<EntryCustomization>> _customizations = new();
    private readonly Action<Exception> _reportError;
    private Action<ModSettingsTabsBuilder> _configureTabs;
    private IReadOnlyList<ModSettingsTabDefinition> _resolvedTabs;
    private HashSet<ConfigEntryBase> _resolvedTabsEntries;

    // The last layout any tab callback produced successfully. A callback that fails keeps showing it,
    // as a failed registration used to leave the previous layout in place.
    private IReadOnlyList<ModSettingsTabDefinition> _lastWorkingTabs;
    private HashSet<ConfigEntryBase> _failedTabsEntries;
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
    /// Stores the tab layout callback. It runs when the drawers are first built, and again only when the
    /// plugin's config entries have changed since, so it may reference sections and entries that are bound
    /// after this call.
    /// </summary>
    public void ConfigureTabs(Action<ModSettingsTabsBuilder> configure)
    {
        _configureTabs = configure ?? throw new ArgumentNullException(nameof(configure));
        ForgetResolvedTabs();
    }

    public void ClearTabs()
    {
        _configureTabs = null;
        _lastWorkingTabs = null;
        ForgetResolvedTabs();
    }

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

    /// <summary>
    /// The configured tab layout resolved against <paramref name="pluginEntries"/>. A successful result is kept
    /// until the config entries change. A callback that throws is retried on the next build, is reported once per
    /// set of config entries, and resolves to the last working layout (or no tabs).
    /// </summary>
    internal IReadOnlyList<ModSettingsTabDefinition> ResolveTabs(
        IReadOnlyDictionary<string, IReadOnlyList<ConfigEntryBase>> entriesBySection,
        HashSet<ConfigEntryBase> pluginEntries)
    {
        Action<ModSettingsTabsBuilder> configure = _configureTabs;
        if (configure == null)
            return [];

        if (_resolvedTabs != null && _resolvedTabsEntries.SetEquals(pluginEntries))
            return _resolvedTabs;

        IReadOnlyList<ModSettingsTabDefinition> tabs;
        try
        {
            var builder = new ModSettingsTabsBuilder(entriesBySection, PluginGuid);
            configure(builder);
            tabs = builder.Build();
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(configure, _configureTabs))
                return _lastWorkingTabs ?? [];

            if (_failedTabsEntries == null || !_failedTabsEntries.SetEquals(pluginEntries))
            {
                _failedTabsEntries = new HashSet<ConfigEntryBase>(pluginEntries);
                ReportError(_lastWorkingTabs == null
                    ? $"The mod settings tab configuration of '{PluginGuid}' failed; showing sections without tabs."
                    : $"The mod settings tab configuration of '{PluginGuid}' failed; showing the last working tabs.", ex);
            }

            return _lastWorkingTabs ?? [];
        }

        // The callback may have replaced or cleared itself; only remember a result of the current callback.
        if (ReferenceEquals(configure, _configureTabs))
        {
            _resolvedTabs = tabs;
            _resolvedTabsEntries = new HashSet<ConfigEntryBase>(pluginEntries);
            _lastWorkingTabs = tabs;
            _failedTabsEntries = null;
        }

        return tabs;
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

    private void ForgetResolvedTabs()
    {
        _resolvedTabs = null;
        _resolvedTabsEntries = null;
        _failedTabsEntries = null;
    }

    private bool TryGetCustomization(ConfigEntryBase entry, out EntryCustomization customization)
    {
        customization = null;
        if (!_customizations.TryGetValue(entry.Definition, out List<EntryCustomization> candidates))
            return false;

        foreach (EntryCustomization candidate in candidates)
        {
            if (ReferenceEquals(candidate.Entry, entry))
            {
                customization = candidate;
                continue;
            }

            // Registered with an entry that has this plugin's section and key but is not this plugin's entry.
            if (!candidate.WarnedForeign)
            {
                candidate.WarnedForeign = true;
                Warn($"Config entry '{entry.Definition.Section}.{entry.Definition.Key}' customised for plugin '{PluginGuid}' does not belong to it. The customisation is ignored.");
            }
        }

        return customization != null;
    }

    private void Customize(ConfigEntryBase entry, Action<EntryCustomization> apply)
    {
        if (!_customizations.TryGetValue(entry.Definition, out List<EntryCustomization> candidates))
            candidates = [];

        EntryCustomization customization = candidates.Find(c => ReferenceEquals(c.Entry, entry));
        if (customization == null)
        {
            customization = new EntryCustomization { Entry = entry };
            candidates.Add(customization);
        }

        apply(customization);

        if (customization.IsEmpty)
            candidates.Remove(customization);

        if (candidates.Count == 0)
            _customizations.Remove(entry.Definition);
        else
            _customizations[entry.Definition] = candidates;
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
