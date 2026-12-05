using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using ZeepSDK.Settings.Drawers;
using ZeepSDK.Utilities;

namespace ZeepSDK.Settings.Layout;

/// <summary>
/// Holds every customisation of the default settings layout (labels, per-entry drawers, type drawers
/// and tab specs) and resolves them, together with a plugin's config entries, into a
/// <see cref="ModSettingsLayout"/> when a panel is built.
/// </summary>
/// <remarks>
/// Nothing is resolved at registration time. Tab specs are stored as callbacks and validated against the
/// entries that exist when <see cref="Build(string, IEnumerable{ConfigEntryBase})"/> runs, so sections and
/// entries bound after the spec was registered still land in their tabs.
/// </remarks>
internal sealed class ModSettingsLayoutRegistry
{
    public static ModSettingsLayoutRegistry Shared { get; } = new();

    private readonly Dictionary<string, Dictionary<ConfigDefinition, string>> _labelsByPlugin = new();

    private readonly Dictionary<string, Dictionary<ConfigDefinition, ModSettingsConfigEntryDrawDelegate>>
        _entryDrawersByPlugin = new();

    private readonly Dictionary<string, Action<ModSettingsTabsBuilder>> _tabSpecsByPlugin = new();
    private readonly Dictionary<Type, ModSettingsConfigEntryTypeDrawerFactory> _typeDrawers = new();

    public void SetLabel(string pluginGuid, ConfigDefinition definition, string label)
        => Set(_labelsByPlugin, pluginGuid, definition, label);

    public void ClearLabel(string pluginGuid, ConfigDefinition definition)
        => Clear(_labelsByPlugin, pluginGuid, definition);

    public void SetEntryDrawer(string pluginGuid, ConfigDefinition definition, ModSettingsConfigEntryDrawDelegate drawer)
        => Set(_entryDrawersByPlugin, pluginGuid, definition, drawer);

    public void ClearEntryDrawer(string pluginGuid, ConfigDefinition definition)
        => Clear(_entryDrawersByPlugin, pluginGuid, definition);

    /// <summary>
    /// Stores the tab spec for a plugin. It runs each time the plugin's layout is built.
    /// </summary>
    public void ConfigureTabs(string pluginGuid, Action<ModSettingsTabsBuilder> tabSpec)
        => _tabSpecsByPlugin[pluginGuid] = tabSpec ?? throw new ArgumentNullException(nameof(tabSpec));

    public void ClearTabs(string pluginGuid) => _tabSpecsByPlugin.Remove(pluginGuid);

    /// <summary>
    /// Registers a drawer factory for every config entry of <paramref name="settingType"/>, in any plugin.
    /// </summary>
    /// <returns><see langword="true"/> when an existing factory was replaced.</returns>
    public bool SetTypeDrawer(Type settingType, ModSettingsConfigEntryTypeDrawerFactory factory)
    {
        bool replaced = _typeDrawers.ContainsKey(settingType);
        _typeDrawers[settingType] = factory;
        return replaced;
    }

    public void ClearTypeDrawer(Type settingType) => _typeDrawers.Remove(settingType);

    /// <summary>
    /// Whether any entry would show in the settings panel.
    /// </summary>
    public static bool HasVisibleEntries(IEnumerable<ConfigEntryBase> entries)
    {
        foreach (var entry in entries)
        {
            if (entry != null && !ZeepSettingsEntryMetadata.IsHidden(entry))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Builds the layout for a plugin using its registered tab spec. If the spec throws, the error is
    /// captured in <see cref="ModSettingsLayout.TabSpecError"/> and the layout has no tabs.
    /// </summary>
    public ModSettingsLayout Build(string pluginGuid, IEnumerable<ConfigEntryBase> entries)
    {
        _tabSpecsByPlugin.TryGetValue(pluginGuid, out var tabSpec);
        return Build(pluginGuid, entries, tabSpec, captureTabSpecError: true);
    }

    /// <summary>
    /// Builds the layout for a plugin with <paramref name="tabSpec"/> in place of its registered tab spec.
    /// Exceptions from <paramref name="tabSpec"/> propagate.
    /// </summary>
    public ModSettingsLayout Build(
        string pluginGuid,
        IEnumerable<ConfigEntryBase> entries,
        Action<ModSettingsTabsBuilder> tabSpec)
    {
        if (tabSpec == null)
            throw new ArgumentNullException(nameof(tabSpec));

        return Build(pluginGuid, entries, tabSpec, captureTabSpecError: false);
    }

    private ModSettingsLayout Build(
        string pluginGuid,
        IEnumerable<ConfigEntryBase> entries,
        Action<ModSettingsTabsBuilder> tabSpec,
        bool captureTabSpecError)
    {
        if (entries == null)
            throw new ArgumentNullException(nameof(entries));

        _labelsByPlugin.TryGetValue(pluginGuid, out var labels);
        _entryDrawersByPlugin.TryGetValue(pluginGuid, out var entryDrawers);
        var resolver = new RowResolver(labels, entryDrawers, _typeDrawers);

        var entriesBySection = GroupAndSort(entries, labels);

        var sections = new List<ModSettingsLayoutSection>(entriesBySection.Count);
        var sectionsByName = new Dictionary<string, ModSettingsLayoutSection>(StringComparer.Ordinal);
        foreach ((string name, IReadOnlyList<ConfigEntryBase> sectionEntries) in entriesBySection)
        {
            var rows = new List<ModSettingsLayoutRow>(sectionEntries.Count);
            foreach (var entry in sectionEntries)
            {
                if (!ZeepSettingsEntryMetadata.IsHidden(entry))
                    rows.Add(resolver.Resolve(entry, null));
            }

            if (rows.Count == 0)
                continue;

            var section = new ModSettingsLayoutSection(name, rows);
            sections.Add(section);
            sectionsByName.Add(name, section);
        }

        var warnings = new List<string>();
        var tabs = new List<ModSettingsLayoutTab>();
        var assignedSections = new HashSet<string>(StringComparer.Ordinal);
        Exception tabSpecError = null;

        if (tabSpec != null)
        {
            IReadOnlyList<ModSettingsTabDefinition> definitions;
            try
            {
                var builder = new ModSettingsTabsBuilder();
                tabSpec(builder);
                definitions = builder.Build();
            }
            catch (Exception ex) when (captureTabSpecError)
            {
                tabSpecError = ex;
                definitions = [];
            }

            foreach (var definition in definitions)
            {
                var items = new List<ModSettingsLayoutTabItem>(definition.Items.Count);
                foreach (var item in definition.Items)
                {
                    switch (item)
                    {
                        case ModSettingsTabSectionItem sectionItem:
                            string name = sectionItem.SectionName;
                            if (!entriesBySection.ContainsKey(name))
                            {
                                warnings.Add(
                                    $"Mod settings tab configuration for '{pluginGuid}' references unknown section '{name}'. Section was skipped.");
                                break;
                            }

                            if (!assignedSections.Add(name))
                            {
                                warnings.Add(
                                    $"Mod settings tab configuration for '{pluginGuid}' assigns section '{name}' to multiple tabs. Section was skipped.");
                                break;
                            }

                            if (sectionsByName.TryGetValue(name, out var section))
                                items.Add(new ModSettingsLayoutTabSection(section));
                            break;

                        case ModSettingsTabEntryItem entryItem:
                            if (!ZeepSettingsEntryMetadata.IsHidden(entryItem.Entry))
                                items.Add(new ModSettingsLayoutTabRow(resolver.Resolve(entryItem.Entry, entryItem.Label)));
                            break;

                        case ModSettingsTabDrawerItem drawerItem:
                            items.Add(new ModSettingsLayoutTabDrawer(drawerItem.Drawer));
                            break;
                    }
                }

                if (items.Count > 0)
                    tabs.Add(new ModSettingsLayoutTab(definition.Label, items));
            }
        }

        var flatSections = new List<ModSettingsLayoutSection>(sections.Count);
        foreach (var section in sections)
        {
            if (!assignedSections.Contains(section.Name))
                flatSections.Add(section);
        }

        return new ModSettingsLayout(entriesBySection, sections, tabs, flatSections, warnings, tabSpecError);
    }

    private static Dictionary<string, IReadOnlyList<ConfigEntryBase>> GroupAndSort(
        IEnumerable<ConfigEntryBase> entries,
        IReadOnlyDictionary<ConfigDefinition, string> labels)
    {
        var groups = new Dictionary<string, List<ConfigEntryBase>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var entry in entries)
        {
            if (entry == null)
                continue;

            string section = entry.Definition.Section;
            if (!groups.TryGetValue(section, out var group))
            {
                groups.Add(section, group = []);
                order.Add(section);
            }

            group.Add(entry);
        }

        var result = new Dictionary<string, IReadOnlyList<ConfigEntryBase>>(order.Count, StringComparer.Ordinal);
        foreach (string section in order)
        {
            var group = groups[section];
            group.Sort((a, b) =>
            {
                int cmp = NaturalStringComparer.Instance.Compare(SortKey(a, labels), SortKey(b, labels));
                return cmp != 0
                    ? cmp
                    : string.Compare(a.Definition.Key, b.Definition.Key, StringComparison.Ordinal);
            });
            result.Add(section, group);
        }

        return result;
    }

    private static string SortKey(ConfigEntryBase entry, IReadOnlyDictionary<ConfigDefinition, string> labels)
    {
        if (labels != null && labels.TryGetValue(entry.Definition, out var label) && label != null)
            return label;

        return entry.Definition.Key;
    }

    private static void Set<T>(
        Dictionary<string, Dictionary<ConfigDefinition, T>> byPlugin,
        string pluginGuid,
        ConfigDefinition definition,
        T value)
    {
        if (!byPlugin.TryGetValue(pluginGuid, out var values))
            byPlugin[pluginGuid] = values = new Dictionary<ConfigDefinition, T>();

        values[definition] = value;
    }

    private static void Clear<T>(
        Dictionary<string, Dictionary<ConfigDefinition, T>> byPlugin,
        string pluginGuid,
        ConfigDefinition definition)
    {
        if (!byPlugin.TryGetValue(pluginGuid, out var values))
            return;

        values.Remove(definition);
        if (values.Count == 0)
            byPlugin.Remove(pluginGuid);
    }

    /// <summary>
    /// Resolves one entry's label and decides drawer precedence: per-entry callback, then a type factory
    /// that returns a drawer, then the built-in row.
    /// </summary>
    private readonly struct RowResolver
    {
        private readonly IReadOnlyDictionary<ConfigDefinition, string> _labels;
        private readonly IReadOnlyDictionary<ConfigDefinition, ModSettingsConfigEntryDrawDelegate> _entryDrawers;
        private readonly IReadOnlyDictionary<Type, ModSettingsConfigEntryTypeDrawerFactory> _typeDrawers;

        public RowResolver(
            IReadOnlyDictionary<ConfigDefinition, string> labels,
            IReadOnlyDictionary<ConfigDefinition, ModSettingsConfigEntryDrawDelegate> entryDrawers,
            IReadOnlyDictionary<Type, ModSettingsConfigEntryTypeDrawerFactory> typeDrawers)
        {
            _labels = labels;
            _entryDrawers = entryDrawers;
            _typeDrawers = typeDrawers;
        }

        public ModSettingsLayoutRow Resolve(ConfigEntryBase entry, string explicitLabel)
        {
            string label = explicitLabel;
            if (label == null && _labels != null)
                _labels.TryGetValue(entry.Definition, out label);

            if (_entryDrawers != null && _entryDrawers.TryGetValue(entry.Definition, out var entryDrawer))
                return new ModSettingsLayoutRow(entry, label, ModSettingsRowDrawerKind.Entry, entryDrawer, null);

            if (_typeDrawers.TryGetValue(entry.SettingType, out var factory))
            {
                IZeepSettingsDrawer typeDrawer = factory(entry, label);
                if (typeDrawer != null)
                    return new ModSettingsLayoutRow(entry, label, ModSettingsRowDrawerKind.Type, null, typeDrawer);
            }

            return new ModSettingsLayoutRow(entry, label, ModSettingsRowDrawerKind.Default, null, null);
        }
    }
}
