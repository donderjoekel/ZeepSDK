using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using ZeepSDK.Utilities;

namespace ZeepSDK.Playlist;

/// <summary>
/// Translates a playlist payload to and from its file contents.
/// </summary>
internal interface IPlaylistCodec<T> where T : class
{
    /// <summary>The name the playlist currently carries; it decides the file it is saved to.</summary>
    string GetName(T playlist);

    string Serialize(T playlist);

    /// <summary>Returns the playlist, or null when the contents hold none. May throw on malformed contents.</summary>
    T Deserialize(string contents);
}

/// <summary>
/// The playlists in one directory, indexed by name (case-insensitive, unique).
/// The store keeps the index, the files and the playlist instances it hands out coherent:
/// a saved instance is found by its current name, a renamed one no longer by its old name,
/// and every indexed playlist has exactly one file.
/// </summary>
internal sealed class PlaylistStore<T> where T : class
{
    internal const int MaximumPlaylistFiles = 1000;
    internal const long MaximumPlaylistBytes = 2 * 1024 * 1024;
    private const string SearchPattern = "*.zeeplist";

    private static readonly ManualLogSource logger = LoggerFactory.GetLogger(typeof(PlaylistStore<T>));

    private readonly string directoryPath;
    private readonly IPlaylistCodec<T> codec;
    private readonly object gate = new();
    private readonly ConditionalWeakTable<T, object> provenance = new();
    private Dictionary<string, Entry> entriesByName;
    private IReadOnlyList<T> snapshot = Array.Empty<T>();

    public PlaylistStore(string directoryPath, IPlaylistCodec<T> codec)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
            throw new ArgumentException("Playlist directory cannot be empty.", nameof(directoryPath));

        this.directoryPath = Path.GetFullPath(directoryPath);
        this.codec = codec ?? throw new ArgumentNullException(nameof(codec));
    }

    /// <summary>All indexed playlists, ordered by name. Loads the directory on first use.</summary>
    public IReadOnlyList<T> Playlists
    {
        get
        {
            lock (gate)
            {
                EnsureLoaded();
                return snapshot;
            }
        }
    }

    /// <summary>Finds a playlist by name, ignoring case.</summary>
    /// <exception cref="ArgumentException">The name is not a valid playlist name.</exception>
    public T Find(string name)
    {
        PlaylistPath.Resolve(directoryPath, name);
        lock (gate)
        {
            EnsureLoaded();
            return entriesByName.TryGetValue(name, out Entry entry) ? entry.Playlist : null;
        }
    }

    /// <summary>Discards the index and reads the directory again.</summary>
    public void Reload()
    {
        lock (gate)
        {
            entriesByName = Load();
            RefreshSnapshot();
        }
    }

    /// <summary>
    /// Writes the playlist to the file for its current name and indexes it under that name.
    /// When the playlist was indexed under another name, or loaded from another file, that file is removed.
    /// </summary>
    /// <exception cref="ArgumentException">The name is not a valid playlist name.</exception>
    /// <exception cref="InvalidOperationException">Another playlist owns the name or destination file.</exception>
    public void Save(T playlist)
    {
        if (playlist == null)
            throw new ArgumentNullException(nameof(playlist));

        string name = codec.GetName(playlist);
        string path = PlaylistPath.Resolve(directoryPath, name);

        lock (gate)
        {
            EnsureLoaded();
            Entry previous = FindSource(playlist);
            if (entriesByName.TryGetValue(name, out Entry holder) && holder != previous)
                throw new InvalidOperationException($"A playlist named '{name}' already exists.");
            if (entriesByName.Values.Any(entry => entry != previous &&
                    string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"The destination file for '{name}' belongs to another playlist.");

            string contents = codec.Serialize(playlist);

            Write(path, contents, previous?.Path);

            if (previous != null)
                entriesByName.Remove(previous.Name);
            // Only the saved instance may edit this entry until the next reload.
            Entry saved = new(name, path, playlist, new object());
            Track(saved);
            entriesByName[name] = saved;
            RefreshSnapshot();
        }
    }

    /// <summary>Removes the playlist's file and its index entry.</summary>
    /// <returns>False when the playlist is not in the store.</returns>
    public bool Delete(T playlist)
    {
        if (playlist == null)
            throw new ArgumentNullException(nameof(playlist));

        lock (gate)
        {
            EnsureLoaded();
            Entry entry = FindEntry(playlist);
            if (entry == null)
                return false;

            if (File.Exists(entry.Path))
                File.Delete(entry.Path);
            entriesByName.Remove(entry.Name);
            RefreshSnapshot();
            return true;
        }
    }

    private void Write(string path, string contents, string previousPath)
    {
        bool moved = previousPath != null && !string.Equals(previousPath, path, StringComparison.Ordinal);
        if (!moved)
        {
            AtomicFile.WriteAllText(path, contents);
            return;
        }

        if (!string.Equals(previousPath, path, StringComparison.OrdinalIgnoreCase))
        {
            AtomicFile.WriteAllText(path, contents);
            DeleteQuietly(previousPath);
            return;
        }

        // Only the case differs. On a case-insensitive filesystem both paths are the same file, so
        // writing first and deleting after would delete the new contents, and writing over it keeps
        // the old casing. Move the old file aside, write the new one, then drop the old one.
        string asidePath = Path.Combine(
            Path.GetDirectoryName(previousPath)!,
            $".{Path.GetFileName(previousPath)}.{Guid.NewGuid():N}.tmp");
        bool hadPrevious = File.Exists(previousPath);
        if (hadPrevious)
            File.Move(previousPath, asidePath);

        try
        {
            AtomicFile.WriteAllText(path, contents);
        }
        catch
        {
            if (hadPrevious && !File.Exists(previousPath))
                File.Move(asidePath, previousPath);
            throw;
        }

        if (hadPrevious)
            DeleteQuietly(asidePath);
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception e)
        {
            logger.LogWarning($"Failed to remove previous playlist file at {path}: {e}");
        }
    }

    private void Track(Entry entry)
    {
        provenance.Remove(entry.Playlist);
        provenance.Add(entry.Playlist, entry.Identity);
    }

    private Entry FindSource(T playlist)
    {
        if (!provenance.TryGetValue(playlist, out object identity))
            return null;

        return entriesByName.Values.FirstOrDefault(entry => entry.Identity == identity);
    }

    private Entry FindEntry(T playlist)
    {
        foreach (Entry entry in entriesByName.Values)
        {
            if (ReferenceEquals(entry.Playlist, playlist))
                return entry;
        }

        return null;
    }

    private void EnsureLoaded()
    {
        if (entriesByName != null)
            return;

        entriesByName = Load();
        RefreshSnapshot();
    }

    private Dictionary<string, Entry> Load()
    {
        Dictionary<string, Entry> loaded = new(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(directoryPath))
            return loaded;

        foreach (string path in Directory.EnumerateFiles(directoryPath, SearchPattern).Take(MaximumPlaylistFiles))
        {
            string contents;
            try
            {
                if (new FileInfo(path).Length > MaximumPlaylistBytes)
                {
                    logger.LogWarning($"Skipping oversized playlist at {path}");
                    continue;
                }

                contents = File.ReadAllText(path);
            }
            catch (Exception e)
            {
                logger.LogError($"Failed to read playlist at {path}: {e}");
                continue;
            }

            T playlist;
            string name;
            try
            {
                playlist = codec.Deserialize(contents);
                name = playlist == null ? null : codec.GetName(playlist);
            }
            catch (Exception e)
            {
                logger.LogError($"Failed to deserialize playlist at {path}: {e}");
                continue;
            }

            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (loaded.ContainsKey(name))
            {
                logger.LogWarning($"Skipping duplicate playlist name '{name}' at {path}");
                continue;
            }

            string fullPath = Path.GetFullPath(path);
            // A reload replaces the payload, but an editor can still save to the same indexed source.
            object identity = new();
            if (entriesByName != null && entriesByName.TryGetValue(name, out Entry previous) &&
                string.Equals(previous.Path, fullPath, StringComparison.Ordinal))
                identity = previous.Identity;

            Entry entry = new(name, fullPath, playlist, identity);
            loaded.Add(name, entry);
            Track(entry);
        }

        return loaded;
    }

    private void RefreshSnapshot()
    {
        snapshot = new ReadOnlyCollection<T>(entriesByName.Values
            .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .Select(entry => entry.Playlist)
            .ToArray());
    }

    private sealed class Entry
    {
        public Entry(string name, string path, T playlist, object identity)
        {
            Name = name;
            Path = path;
            Playlist = playlist;
            Identity = identity;
        }

        public string Name { get; }
        public string Path { get; }
        public T Playlist { get; }
        public object Identity { get; }
    }
}
