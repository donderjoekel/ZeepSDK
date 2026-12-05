using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Xunit;
using ZeepSDK.Playlist;

namespace ZeepSDK.Tests;

public class PlaylistStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"zeepsdk-playlists-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, true);
    }

    [Fact]
    public void MissingDirectoryLoadsAsEmpty()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();

        Assert.Empty(store.Playlists);
        Assert.Null(store.Find("anything"));
    }

    [Fact]
    public void LoadsPlaylistsByNameCaseInsensitively()
    {
        WriteFile("first", new TestPlaylist { name = "First" });
        WriteFile("second", new TestPlaylist { name = "second" });
        PlaylistStore<TestPlaylist> store = CreateStore();

        Assert.Equal(new[] { "First", "second" }, store.Playlists.Select(p => p.name));
        Assert.Same(store.Find("first"), store.Find("FIRST"));
        Assert.Equal("second", store.Find("Second").name);
    }

    [Fact]
    public void SkipsDuplicateNamesKeepingOne()
    {
        WriteFile("a", new TestPlaylist { name = "Same" });
        WriteFile("b", new TestPlaylist { name = "same" });
        PlaylistStore<TestPlaylist> store = CreateStore();

        Assert.Single(store.Playlists);
        Assert.NotNull(store.Find("SAME"));
    }

    [Fact]
    public void SkipsOversizedMalformedAndNamelessFiles()
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "big.zeeplist"),
            JsonConvert.SerializeObject(new TestPlaylist { name = "Big" }) +
            new string(' ', (int)PlaylistStore<TestPlaylist>.MaximumPlaylistBytes));
        File.WriteAllText(Path.Combine(root, "broken.zeeplist"), "{ not json");
        File.WriteAllText(Path.Combine(root, "null.zeeplist"), "null");
        File.WriteAllText(Path.Combine(root, "deep.zeeplist"),
            new string('[', 100) + new string(']', 100));
        WriteFile("nameless", new TestPlaylist { name = "  " });
        File.WriteAllText(Path.Combine(root, "other.txt"), JsonConvert.SerializeObject(new TestPlaylist { name = "Txt" }));
        WriteFile("good", new TestPlaylist { name = "Good" });
        PlaylistStore<TestPlaylist> store = CreateStore();

        Assert.Equal(new[] { "Good" }, store.Playlists.Select(p => p.name));
    }

    [Fact]
    public void LoadsAtMostTheMaximumNumberOfFiles()
    {
        for (int i = 0; i <= PlaylistStore<TestPlaylist>.MaximumPlaylistFiles; i++)
            WriteFile($"p{i}", new TestPlaylist { name = $"p{i}" });
        PlaylistStore<TestPlaylist> store = CreateStore();

        Assert.Equal(PlaylistStore<TestPlaylist>.MaximumPlaylistFiles, store.Playlists.Count);
    }

    [Fact]
    public void SaveWritesFileAndIndexesTheSameInstance()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist playlist = new() { name = "Mine", levels = { "one" } };

        store.Save(playlist);

        Assert.Same(playlist, store.Find("mine"));
        Assert.Same(playlist, Assert.Single(store.Playlists));
        Assert.Equal(new[] { "Mine.zeeplist" }, FileNames());
        TestPlaylist reloaded = CreateStore().Find("Mine");
        Assert.Equal(new[] { "one" }, reloaded.levels);
    }

    [Fact]
    public void SavingAgainOverwritesInPlace()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist playlist = new() { name = "Mine" };
        store.Save(playlist);

        playlist.levels.Add("two");
        store.Save(playlist);

        Assert.Equal(new[] { "Mine.zeeplist" }, FileNames());
        Assert.Equal(new[] { "two" }, CreateStore().Find("Mine").levels);
    }

    [Fact]
    public void SaveRejectsANameHeldByAnotherPlaylist()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist original = new() { name = "Taken", levels = { "original" } };
        store.Save(original);

        Assert.Throws<InvalidOperationException>(() => store.Save(new TestPlaylist { name = "TAKEN" }));

        Assert.Same(original, store.Find("taken"));
        Assert.Equal(new[] { "original" }, CreateStore().Find("Taken").levels);
    }

    [Theory]
    [InlineData("destination")]
    [InlineData("DESTINATION")]
    public void SaveRejectsAFileOwnedByAPlaylistWithADifferentName(string destination)
    {
        WriteFile("destination", new TestPlaylist { name = "Owner", levels = { "original" } });
        WriteFile("legacy", new TestPlaylist { name = "Source" });
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist source = store.Find("Source");

        source.name = destination;
        Assert.Throws<InvalidOperationException>(() => store.Save(source));

        Assert.Same(source, store.Find("Source"));
        Assert.Null(store.Find(destination));
        Assert.Equal(new[] { "destination.zeeplist", "legacy.zeeplist" }, FileNames());
        Assert.Equal(new[] { "original" }, CreateStore().Find("Owner").levels);
    }

    [Fact]
    public void RenameRejectsANameHeldByAnotherPlaylist()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist first = new() { name = "First" };
        TestPlaylist second = new() { name = "Second" };
        store.Save(first);
        store.Save(second);

        second.name = "first";
        Assert.Throws<InvalidOperationException>(() => store.Save(second));

        Assert.Same(first, store.Find("First"));
        Assert.Same(second, store.Find("Second"));
        Assert.Equal(new[] { "First.zeeplist", "Second.zeeplist" }, FileNames());
    }

    [Fact]
    public void RenameMovesTheFileAndReindexes()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist playlist = new() { name = "Old" };
        store.Save(playlist);

        playlist.name = "New";
        store.Save(playlist);

        Assert.Null(store.Find("Old"));
        Assert.Same(playlist, store.Find("new"));
        Assert.Same(playlist, Assert.Single(store.Playlists));
        Assert.Equal(new[] { "New.zeeplist" }, FileNames());
        Assert.Equal(new[] { "New" }, CreateStore().Playlists.Select(p => p.name));
    }

    [Fact]
    public void RenameOfALoadedPlaylistMovesItsFile()
    {
        WriteFile("Old", new TestPlaylist { name = "Old" });
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist playlist = store.Find("Old");

        playlist.name = "New";
        store.Save(playlist);

        Assert.Equal(new[] { "New.zeeplist" }, FileNames());
    }

    [Fact]
    public void CaseOnlyRenameLeavesOneFileWithTheNewCasing()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist playlist = new() { name = "Mixed" };
        store.Save(playlist);

        playlist.name = "MIXED";
        store.Save(playlist);

        Assert.Same(playlist, store.Find("mixed"));
        Assert.Equal(new[] { "MIXED.zeeplist" }, FileNames());
        Assert.Equal(new[] { "MIXED" }, CreateStore().Playlists.Select(p => p.name));
    }

    [Fact]
    public void SavingAnUnindexedPlaylistNeverRemovesAnotherPlaylistsFile()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist existing = new() { name = "Shared" };
        store.Save(existing);

        TestPlaylist stranger = new() { name = "Shared" };
        stranger.name = "Elsewhere";
        store.Save(stranger);

        Assert.Same(existing, store.Find("Shared"));
        Assert.Same(stranger, store.Find("Elsewhere"));
        Assert.Equal(new[] { "Elsewhere.zeeplist", "Shared.zeeplist" }, FileNames());
    }

    [Fact]
    public void SavingAPlaylistLoadedFromAMismatchedFileNameReplacesThatFile()
    {
        WriteFile("legacy-file", new TestPlaylist { name = "Real Name" });
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist playlist = store.Find("Real Name");

        store.Save(playlist);

        Assert.Equal(new[] { "Real Name.zeeplist" }, FileNames());
        Assert.Single(CreateStore().Playlists);
    }

    [Fact]
    public void DeleteRemovesTheFileAndTheIndexEntry()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist keep = new() { name = "Keep" };
        TestPlaylist drop = new() { name = "Drop" };
        store.Save(keep);
        store.Save(drop);

        Assert.True(store.Delete(drop));

        Assert.Null(store.Find("Drop"));
        Assert.Same(keep, Assert.Single(store.Playlists));
        Assert.Equal(new[] { "Keep.zeeplist" }, FileNames());
        Assert.False(store.Delete(drop));
        store.Save(new TestPlaylist { name = "drop" });
    }

    [Fact]
    public void ReloadPicksUpExternalChanges()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        Assert.Empty(store.Playlists);

        WriteFile("external", new TestPlaylist { name = "External" });
        store.Reload();

        Assert.NotNull(store.Find("external"));
    }

    [Fact]
    public void RenameAfterReloadRemovesTheOriginalIndexedFile()
    {
        WriteFile("legacy", new TestPlaylist { name = "Old" });
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist edited = store.Find("Old");
        edited.name = "New";

        store.Reload();
        Assert.NotSame(edited, store.Find("Old"));
        store.Save(edited);

        Assert.Null(store.Find("Old"));
        Assert.Same(edited, Assert.Single(store.Playlists));
        Assert.Equal(new[] { "New.zeeplist" }, FileNames());
    }

    [Fact]
    public void RenameAfterReloadDoesNotRemoveAReplacementAtTheOldPath()
    {
        WriteFile("legacy", new TestPlaylist { name = "Old" });
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist edited = store.Find("Old");
        edited.name = "New";

        WriteFile("legacy", new TestPlaylist { name = "Replacement" });
        store.Reload();
        store.Save(edited);

        Assert.NotNull(store.Find("Replacement"));
        Assert.Same(edited, store.Find("New"));
        Assert.Equal(new[] { "New.zeeplist", "legacy.zeeplist" }, FileNames());
    }

    [Fact]
    public void RenameAfterDeletionAndRecreationDoesNotRemoveTheRecreatedEntry()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        TestPlaylist edited = new() { name = "Old" };
        store.Save(edited);
        store.Reload();
        Assert.True(store.Delete(store.Find("Old")));

        TestPlaylist replacement = new() { name = "Old" };
        store.Save(replacement);
        edited.name = "New";
        store.Save(edited);

        Assert.Same(replacement, store.Find("Old"));
        Assert.Same(edited, store.Find("New"));
        Assert.Equal(new[] { "New.zeeplist", "Old.zeeplist" }, FileNames());
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("sub/playlist")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("name.")]
    [InlineData("name ")]
    [InlineData("")]
    [InlineData("CON")]
    [InlineData("nul.json")]
    public void RejectsUnsafeNames(string name)
    {
        PlaylistStore<TestPlaylist> store = CreateStore();

        Assert.Throws<ArgumentException>(() => store.Find(name));
        Assert.Throws<ArgumentException>(() => store.Save(new TestPlaylist { name = name }));
        Assert.Empty(store.Playlists);
        Assert.False(Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any());
    }

    [Fact]
    public void RejectsRootedNames()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();
        string rootedName = Path.Combine(Path.GetPathRoot(root)!, "escape");

        Assert.Throws<ArgumentException>(() => store.Find(rootedName));
        Assert.Throws<ArgumentException>(() => store.Save(new TestPlaylist { name = rootedName }));
    }

    [Fact]
    public void AcceptsUnicodeNames()
    {
        PlaylistStore<TestPlaylist> store = CreateStore();

        store.Save(new TestPlaylist { name = "Médailles 旅行" });

        Assert.Equal(new[] { "Médailles 旅行.zeeplist" }, FileNames());
    }

    private PlaylistStore<TestPlaylist> CreateStore() => new(root, new TestPlaylistCodec());

    private void WriteFile(string fileName, TestPlaylist playlist)
    {
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, fileName + ".zeeplist"), JsonConvert.SerializeObject(playlist));
    }

    private string[] FileNames() => Directory.EnumerateFiles(root)
        .Select(Path.GetFileName)
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToArray();

    public sealed class TestPlaylist
    {
        public string name;
        public List<string> levels = new();
    }

    private sealed class TestPlaylistCodec : IPlaylistCodec<TestPlaylist>
    {
        public string GetName(TestPlaylist playlist) => playlist.name;

        public string Serialize(TestPlaylist playlist) => JsonConvert.SerializeObject(playlist);

        public TestPlaylist Deserialize(string json) =>
            JsonConvert.DeserializeObject<TestPlaylist>(json, new JsonSerializerSettings { MaxDepth = 64 });
    }
}
