using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using Imui.Core;
using Xunit;
using ZeepSDK.Settings;
using ZeepSDK.Settings.Drawers;

namespace ZeepSDK.Tests;

public class ModSettingsProfileTests
{
    private const string Guid = "com.example.mod";

    private sealed class FakeDrawer(string description) : IZeepSettingsDrawer
    {
        public string Description { get; } = description;

        public void Draw(ImGui gui, ZeepSettingsDrawContext context)
        {
        }

        public override string ToString() => Description;
    }

    private sealed class RecordingKit : IModSettingsDrawerKit
    {
        public IZeepSettingsDrawer Header(string section) => new FakeDrawer($"header:{section}");

        public IZeepSettingsDrawer Entry(ConfigEntryBase entry, string label)
            => new FakeDrawer($"entry:{Name(entry)}" + (label == null ? string.Empty : $"|{label}"));

        public IZeepSettingsDrawer Separator() => new FakeDrawer("sep");

        public IZeepSettingsDrawer SectionSpacing() => new FakeDrawer("space");

        public IZeepSettingsDrawer Tabs(IReadOnlyList<ModSettingsTabContent> tabs)
            => new FakeDrawer("tabs[" + string.Join("; ", tabs.Select(t => $"{t.Label}: {Describe(t.Drawers)}")) + "]");
    }

    private static readonly RecordingKit Kit = new();

    private static string Name(ConfigEntryBase entry) => $"{entry.Definition.Section}.{entry.Definition.Key}";

    private static string Describe(IEnumerable<IZeepSettingsDrawer> drawers)
        => string.Join(", ", drawers.Select(d => d.ToString()));

    private static ModSettingsProfile NewProfile(ModSettingsTypeDrawers typeDrawers = null)
        => new(Guid, typeDrawers ?? new ModSettingsTypeDrawers());

    private static string Build(ModSettingsProfile profile, params ConfigEntryBase[] entries)
        => Describe(profile.BuildDrawers(entries, Kit));

    private static ConfigEntry<bool> Bool(string section, string key, string description = "")
        => new(section, key, description);

    [Fact]
    public void DefaultLayout_SectionsInBindOrder_WithHeaderEntrySeparatorAndSpacing()
    {
        var b = Bool("B", "One");
        var a = Bool("A", "Two");

        Assert.Equal(
            "header:B, entry:B.One, sep, space, header:A, entry:A.Two, sep, space",
            Build(NewProfile(), b, a));
    }

    [Fact]
    public void DefaultLayout_SortsEntriesNaturallyByKey()
    {
        var item10 = Bool("S", "Item10");
        var item2 = Bool("S", "Item2");

        Assert.Equal(
            "header:S, entry:S.Item2, sep, entry:S.Item10, sep, space",
            Build(NewProfile(), item10, item2));
    }

    [Fact]
    public void Labels_DriveSortOrderAndArePassedToTheRow()
    {
        var alpha = Bool("S", "Alpha");
        var beta = Bool("S", "Beta");
        var profile = NewProfile();

        profile.SetLabel(alpha, "Zeta", pluginEntries: null);

        Assert.Equal(
            "header:S, entry:S.Beta, sep, entry:S.Alpha|Zeta, sep, space",
            Build(profile, alpha, beta));
    }

    [Fact]
    public void Labels_EqualSortKeysFallBackToOrdinalKeyOrder()
    {
        var b = Bool("S", "b");
        var a = Bool("S", "a");
        var profile = NewProfile();
        profile.SetLabel(a, "Same", null);
        profile.SetLabel(b, "Same", null);

        Assert.Equal(
            "header:S, entry:S.a|Same, sep, entry:S.b|Same, sep, space",
            Build(profile, b, a));
    }

    [Fact]
    public void ClearLabel_RestoresTheConfigKey()
    {
        var entry = Bool("S", "Key");
        var profile = NewProfile();
        profile.SetLabel(entry, "Label", null);
        profile.ClearLabel(entry, null);

        Assert.Equal("header:S, entry:S.Key, sep, space", Build(profile, entry));
    }

    [Theory]
    [InlineData("[hide] internal")]
    [InlineData("[hidden] internal")]
    [InlineData("[HIDE] internal")]
    public void HiddenEntries_AreSkipped(string description)
    {
        var hidden = Bool("S", "Hidden", description);
        var shown = Bool("S", "Shown");

        Assert.Equal("header:S, entry:S.Shown, sep, space", Build(NewProfile(), hidden, shown));
    }

    [Fact]
    public void SectionWithOnlyHiddenEntries_KeepsItsHeaderWithoutSpacing()
    {
        var hidden = Bool("S", "Hidden", "[hide]");

        Assert.Equal("header:S", Build(NewProfile(), hidden));
    }

    [Fact]
    public void ButtonPrefix_OnlyAppliesToBoolEntries()
    {
        Assert.True(ZeepSettingsEntryMetadata.IsButton(Bool("S", "Run", "[button] Run it")));
        Assert.True(ZeepSettingsEntryMetadata.IsButton(Bool("S", "Run", "[BUTTON] Run it")));
        Assert.False(ZeepSettingsEntryMetadata.IsButton(new ConfigEntry<int>("S", "Run", "[button] Run it")));
        Assert.False(ZeepSettingsEntryMetadata.IsHidden(Bool("S", "Run", "[button] Run it")));
    }

    [Fact]
    public void Precedence_PerEntryDrawerBeatsTypeDrawerBeatsDefault()
    {
        var typeDrawers = new ModSettingsTypeDrawers();
        typeDrawers.Register(typeof(bool), (e, l) => new FakeDrawer($"type:{Name(e)}"));
        var profile = NewProfile(typeDrawers);

        var custom = Bool("S", "A");
        var typed = Bool("S", "B");
        var other = new ConfigEntry<int>("S", "C");
        profile.SetEntryDrawer(custom, (e, l) => new FakeDrawer($"custom:{Name(e)}"), null);

        Assert.Equal(
            "header:S, custom:S.A, sep, type:S.B, sep, entry:S.C, sep, space",
            Build(profile, custom, typed, other));
    }

    [Fact]
    public void Precedence_ClearingTheEntryDrawerFallsBackToTheTypeDrawer()
    {
        var typeDrawers = new ModSettingsTypeDrawers();
        typeDrawers.Register(typeof(bool), (e, l) => new FakeDrawer("type"));
        var profile = NewProfile(typeDrawers);
        var entry = Bool("S", "A");
        profile.SetEntryDrawer(entry, (e, l) => new FakeDrawer("custom"), null);
        profile.ClearEntryDrawer(entry, null);

        Assert.Equal("header:S, type, sep, space", Build(profile, entry));
    }

    [Fact]
    public void Precedence_FactoriesReturningNullOrThrowingFallThrough()
    {
        var typeDrawers = new ModSettingsTypeDrawers();
        typeDrawers.Register(typeof(bool), (e, l) => null);
        var profile = NewProfile(typeDrawers);
        var entry = Bool("S", "A");
        profile.SetEntryDrawer(entry, (e, l) => throw new InvalidOperationException("boom"), null);

        Assert.Equal("header:S, entry:S.A, sep, space", Build(profile, entry));
    }

    [Fact]
    public void Factories_ReceiveTheResolvedLabelOrNull()
    {
        var labels = new List<string>();
        var typeDrawers = new ModSettingsTypeDrawers();
        typeDrawers.Register(typeof(bool), (e, l) =>
        {
            labels.Add(l);
            return new FakeDrawer("type");
        });
        var profile = NewProfile(typeDrawers);
        var labelled = Bool("S", "A");
        var plain = Bool("S", "B");
        profile.SetLabel(labelled, "Label", null);

        Build(profile, labelled, plain);

        // "B" sorts before "Label".
        Assert.Equal([null, "Label"], labels);
    }

    [Fact]
    public void Tabs_ConfiguredBeforeEntriesAreBound_ResolveWhenBuilt()
    {
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Main", "General"));

        // Nothing bound yet: no tabs, nothing to show.
        Assert.Equal(string.Empty, Build(profile));

        var general = Bool("General", "Enabled");
        var other = Bool("Other", "Thing");

        Assert.Equal(
            "tabs[Main: header:General, entry:General.Enabled, sep, space], header:Other, entry:Other.Thing, sep, space",
            Build(profile, general, other));
    }

    [Fact]
    public void Tabs_EntryPulledIntoATab_IsNotRepeatedInItsSection()
    {
        var pulled = Bool("Tools", "Rebuild");
        var stays = Bool("Tools", "Verbose");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Actions").Entry(pulled, "Rebuild cache"));

        Assert.Equal(
            "tabs[Actions: entry:Tools.Rebuild|Rebuild cache, sep], header:Tools, entry:Tools.Verbose, sep, space",
            Build(profile, pulled, stays));
    }

    [Fact]
    public void Tabs_SectionWhoseEntriesAreAllPulledIntoTabs_IsNotShownFlat()
    {
        var pulled = Bool("Tools", "Rebuild");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Actions").Entry(pulled));

        Assert.Equal("tabs[Actions: entry:Tools.Rebuild, sep]", Build(profile, pulled));
    }

    [Fact]
    public void Tabs_EntryPulledIntoAnotherTab_IsRemovedFromATabbedSection()
    {
        var pulled = Bool("General", "Special");
        var stays = Bool("General", "Normal");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs =>
        {
            tabs.Tab("Main", "General");
            tabs.Tab("Extra").Entry(pulled);
        });

        Assert.Equal(
            "tabs[Main: header:General, entry:General.Normal, sep, space; Extra: entry:General.Special, sep]",
            Build(profile, pulled, stays));
    }

    [Fact]
    public void Tabs_ForeignEntryIsRejected()
    {
        var own = Bool("General", "Enabled");
        var foreign = Bool("General", "Enabled");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Main").Entry(foreign));

        Assert.Equal("header:General, entry:General.Enabled, sep, space", Build(profile, own));
    }

    [Fact]
    public void Tabs_UnknownAndDuplicateSectionsAreSkipped()
    {
        var a = Bool("A", "One");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs =>
        {
            tabs.Tab("First", "A", "Missing");
            tabs.Tab("Second", "A");
        });

        Assert.Equal("tabs[First: header:A, entry:A.One, sep, space]", Build(profile, a));
    }

    [Fact]
    public void Tabs_CustomDrawerItemsKeepTheirPosition()
    {
        var a = Bool("A", "One");
        var help = new FakeDrawer("help");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Main").Drawer(help).Section("A"));

        Assert.Equal("tabs[Main: help, header:A, entry:A.One, sep, space]", Build(profile, a));
    }

    [Fact]
    public void Tabs_ThrowingConfigurationFallsBackToFlatSections()
    {
        var a = Bool("A", "One");
        var profile = NewProfile();
        profile.ConfigureTabs(_ => throw new InvalidOperationException("boom"));

        Assert.Equal("header:A, entry:A.One, sep, space", Build(profile, a));
    }

    [Fact]
    public void Tabs_ClearRestoresFlatLayout()
    {
        var a = Bool("A", "One");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Main", "A"));
        profile.ClearTabs();

        Assert.Equal("header:A, entry:A.One, sep, space", Build(profile, a));
    }

    [Fact]
    public void ForeignEntries_RejectedEagerlyWhenPluginEntriesAreKnown()
    {
        var own = Bool("S", "Key");
        var foreign = Bool("S", "Key");
        var profile = NewProfile();

        Assert.False(profile.SetLabel(foreign, "Hijacked", [own]));
        Assert.False(profile.SetEntryDrawer(foreign, (e, l) => new FakeDrawer("hijacked"), [own]));
        Assert.True(profile.SetLabel(own, "Mine", [own]));

        Assert.Equal("header:S, entry:S.Key|Mine, sep, space", Build(profile, own));
    }

    [Fact]
    public void ForeignEntries_RegisteredBeforePluginEntriesAreKnown_AreIgnoredWhenBuilt()
    {
        var own = Bool("S", "Key");
        var foreign = Bool("S", "Key");
        var profile = NewProfile();

        Assert.True(profile.SetLabel(foreign, "Hijacked", pluginEntries: null));
        Assert.True(profile.SetEntryDrawer(foreign, (e, l) => new FakeDrawer("hijacked"), pluginEntries: null));

        Assert.Equal("header:S, entry:S.Key, sep, space", Build(profile, own));
    }

    [Fact]
    public void EagerAndDeferredValidation_ProduceTheSameLayout()
    {
        var own = Bool("S", "Key");
        var foreign = Bool("S", "Key");

        var eager = NewProfile();
        eager.SetLabel(own, "Mine", [own]);
        eager.SetLabel(foreign, "Theirs", [own]);

        var deferred = NewProfile();
        deferred.SetLabel(own, "Mine", null);
        deferred.SetLabel(foreign, "Theirs", null);
        deferred.SetLabel(own, "Mine", null);

        Assert.Equal(Build(eager, own), Build(deferred, own));
    }

    [Fact]
    public void ForeignEntryRegisteredBeforePluginEntriesAreKnown_DoesNotReplaceOrClearTheOwnedCustomization()
    {
        var own = Bool("S", "Key");
        var foreign = Bool("S", "Key");
        var profile = NewProfile();

        profile.SetLabel(own, "Mine", pluginEntries: null);
        profile.SetEntryDrawer(own, (e, l) => new FakeDrawer($"custom|{l}"), pluginEntries: null);
        profile.SetLabel(foreign, "Theirs", pluginEntries: null);
        profile.SetEntryDrawer(foreign, (e, l) => new FakeDrawer("hijacked"), pluginEntries: null);

        Assert.Equal("header:S, custom|Mine, sep, space", Build(profile, own));

        profile.ClearLabel(foreign, pluginEntries: null);
        profile.ClearEntryDrawer(foreign, pluginEntries: null);

        Assert.Equal("header:S, custom|Mine, sep, space", Build(profile, own));
    }

    [Fact]
    public void Tabs_ConfigurationRunsOncePerSetOfConfigEntries()
    {
        var a = Bool("A", "One");
        var b = Bool("B", "Two");
        var runs = 0;
        var profile = NewProfile();
        profile.ConfigureTabs(tabs =>
        {
            runs++;
            tabs.Tab("Main", "A");
        });

        Build(profile, a);
        Build(profile, a);
        Assert.Equal(1, runs);

        // A newly bound entry re-runs the callback so it can reference it.
        Assert.Equal(
            "tabs[Main: header:A, entry:A.One, sep, space], header:B, entry:B.Two, sep, space",
            Build(profile, a, b));
        Build(profile, b, a);
        Assert.Equal(2, runs);

        // Reconfiguring runs the new callback.
        profile.ConfigureTabs(tabs => runs += 10);
        Build(profile, a, b);
        Assert.Equal(12, runs);
    }

    [Fact]
    public void Tabs_ThrowingConfigurationIsRetriedAndReportedOncePerEntrySet()
    {
        var a = Bool("A", "One");
        var b = Bool("B", "Two");
        var runs = 0;
        var reports = 0;
        var profile = new ModSettingsProfile(Guid, new ModSettingsTypeDrawers(), _ => reports++);
        profile.ConfigureTabs(_ =>
        {
            runs++;
            throw new InvalidOperationException("boom");
        });

        Assert.Equal("header:A, entry:A.One, sep, space", Build(profile, a));
        Assert.Equal("header:A, entry:A.One, sep, space", Build(profile, a));
        Assert.Equal(2, runs);
        Assert.Equal(1, reports);

        Build(profile, a, b);
        Assert.Equal(2, reports);
    }

    [Fact]
    public void Tabs_TransientFailureIsRetriedOnTheNextBuild()
    {
        var a = Bool("A", "One");
        var fail = true;
        var profile = NewProfile();
        profile.ConfigureTabs(tabs =>
        {
            if (fail)
                throw new InvalidOperationException("boom");
            tabs.Tab("Main", "A");
        });

        Assert.Equal("header:A, entry:A.One, sep, space", Build(profile, a));

        fail = false;
        Assert.Equal("tabs[Main: header:A, entry:A.One, sep, space]", Build(profile, a));
    }

    [Fact]
    public void Tabs_FailingReplacementKeepsTheLastWorkingLayout()
    {
        var a = Bool("A", "One");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Main", "A"));
        Assert.Equal("tabs[Main: header:A, entry:A.One, sep, space]", Build(profile, a));

        profile.ConfigureTabs(_ => throw new InvalidOperationException("boom"));

        Assert.Equal("tabs[Main: header:A, entry:A.One, sep, space]", Build(profile, a));
    }

    [Fact]
    public void Provider_DefaultDrawersAreNotAffectedByTabsCreatedOnTheSameBuild()
    {
        var general = Bool("General", "Enabled");
        var profile = NewProfile();
        profile.SetDrawersProvider(build =>
        {
            build.CreateTabContents(t => t.Tab("Main", "General"));
            return build.CreateDefaultDrawers();
        });

        Assert.Equal("header:General, entry:General.Enabled, sep, space", Build(profile, general));
    }

    [Fact]
    public void NullEntry_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => NewProfile().SetLabel(null, "x", null));
    }

    [Fact]
    public void Provider_ReplacesTheDefaultLayoutAndCanComposeIt()
    {
        var a = Bool("A", "One");
        var profile = NewProfile();
        profile.SetDrawersProvider(build => new IZeepSettingsDrawer[] { new FakeDrawer("intro"), null }
            .Concat(build.CreateDefaultDrawers()));

        Assert.Equal("intro, header:A, entry:A.One, sep, space", Build(profile, a));
    }

    [Fact]
    public void Provider_ThatThrowsWhileEnumerating_FallsBackToTheDefaultLayout()
    {
        var a = Bool("A", "One");
        var profile = NewProfile();
        profile.SetDrawersProvider(Throwing);

        Assert.Equal("header:A, entry:A.One, sep, space", Build(profile, a));

        static IEnumerable<IZeepSettingsDrawer> Throwing(ModSettingsBuild build)
        {
            yield return new FakeDrawer("partial");
            throw new InvalidOperationException("boom");
        }
    }

    [Fact]
    public void Provider_FlatSectionsOnlyExcludeConfiguredTabs()
    {
        var general = Bool("General", "Enabled");
        var configured = Bool("Tools", "Rebuild");
        var other = Bool("Tools", "Verbose");
        var profile = NewProfile();
        profile.ConfigureTabs(t => t.Tab("Actions").Entry(configured));
        profile.SetDrawersProvider(build =>
        {
            // Built and discarded: must not hide anything from the flat sections.
            build.CreateTabContents(t => t.Tab("Main", "General").Entry(other));
            return build.CreateFlatSectionDrawers(excludeTabbed: true);
        });

        Assert.Equal(
            "header:General, entry:General.Enabled, sep, space, header:Tools, entry:Tools.Verbose, sep, space",
            Build(profile, general, configured, other));
    }

    [Fact]
    public void Provider_FlatSectionsIncludeEverythingWhenNotExcluding()
    {
        var general = Bool("General", "Enabled");
        var profile = NewProfile();
        profile.ConfigureTabs(t => t.Tab("Main", "General"));
        profile.SetDrawersProvider(build => build.CreateFlatSectionDrawers(excludeTabbed: false));

        Assert.Equal("header:General, entry:General.Enabled, sep, space", Build(profile, general));
    }

    [Fact]
    public void SectionDrawers_IncludeEntriesPulledIntoTabs()
    {
        var pulled = Bool("Tools", "Rebuild");
        var profile = NewProfile();
        profile.ConfigureTabs(tabs => tabs.Tab("Actions").Entry(pulled));
        var build = profile.BeginBuild([pulled], Kit);
        build.CreateDefaultDrawers();

        Assert.Equal("header:Tools, entry:Tools.Rebuild, sep, space", Describe(build.CreateSectionDrawers("Tools")));
        Assert.Empty(build.CreateSectionDrawers("Missing"));
    }

    [Fact]
    public void TypeDrawers_ReportReplacementAndCanBeCleared()
    {
        var typeDrawers = new ModSettingsTypeDrawers();
        Assert.False(typeDrawers.Register(typeof(bool), (e, l) => new FakeDrawer("first")));
        Assert.True(typeDrawers.Register(typeof(bool), (e, l) => new FakeDrawer("second")));

        var entry = Bool("S", "A");
        Assert.Equal("header:S, second, sep, space", Build(NewProfile(typeDrawers), entry));

        typeDrawers.Clear(typeof(bool));
        Assert.Equal("header:S, entry:S.A, sep, space", Build(NewProfile(typeDrawers), entry));
    }

    [Fact]
    public void BuildDrawers_ToleratesMissingConfig()
    {
        Assert.Empty(NewProfile().BuildDrawers(null, Kit));
    }
}
