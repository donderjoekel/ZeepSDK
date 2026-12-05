using System;
using System.Collections.Generic;
using JetBrains.Annotations;
using Newtonsoft.Json;
using ZeepkistNetworking;

namespace ZeepSDK.Playlist;

/// <summary>
/// An API for interacting with playlists
/// </summary>
[PublicAPI]
public class PlaylistApi
{
    private static readonly PlaylistStore<PlaylistSaveJSON> store =
        new(PlaylistPath.DirectoryPath, new PlaylistSaveJsonCodec());

    /// <summary>
    /// Gets a list of all playlists that have been saved to disk
    /// </summary>
    public static IReadOnlyList<PlaylistSaveJSON> GetPlaylists()
    {
        return store.Playlists;
    }

    /// <summary>Reloads playlists from disk and rebuilds the name index.</summary>
    public static void RefreshPlaylists()
    {
        store.Reload();
    }

    /// <summary>
    /// Does a playlist exist or not
    /// </summary>
    /// <param name="name">The name of the playlist</param>
    public static bool Exists(string name)
    {
        return store.Find(name) != null;
    }

    /// <summary>
    /// Tries to get a playlist by name
    /// </summary>
    /// <param name="name">The name of the playlist</param>
    /// <returns>A PlaylistSaveJSON or null if the playlist does not exist</returns>
    public static PlaylistSaveJSON GetPlaylist(string name)
    {
        return store.Find(name);
    }

    /// <summary>
    /// Creates a new playlist and saves it to disk immediately
    /// </summary>
    /// <param name="name">The name of the playlist</param>
    /// <returns>A new playlist or an existing playlist if one is found on disk</returns>
    public static PlaylistSaveJSON CreatePlaylist(string name)
    {
        PlaylistSaveJSON existingPlaylist = GetPlaylist(name);

        if (existingPlaylist != null)
            return existingPlaylist;

        PlaylistSaveJSON playlist = new()
        {
            name = name
        };

        CreateEditor(playlist).Save();

        return playlist;
    }

    /// <summary>
    /// Returns a new editor for a playlist
    /// </summary>
    /// <param name="playlist">An existing playlist</param>
    /// <returns><see cref="IPlaylistEditor"/></returns>
    public static IPlaylistEditor CreateEditor(PlaylistSaveJSON playlist)
    {
        if (playlist == null)
            throw new ArgumentNullException(nameof(playlist));
        return new PlaylistEditor(playlist, store);
    }

    private sealed class PlaylistSaveJsonCodec : IPlaylistCodec<PlaylistSaveJSON>
    {
        private static readonly JsonSerializerSettings readSettings = new() { MaxDepth = 64 };

        public string GetName(PlaylistSaveJSON playlist) => playlist.name;

        public string Serialize(PlaylistSaveJSON playlist) => JsonConvert.SerializeObject(playlist);

        public PlaylistSaveJSON Deserialize(string contents)
        {
            PlaylistSaveJSON playlist = JsonConvert.DeserializeObject<PlaylistSaveJSON>(contents, readSettings);
            if (playlist == null)
                return null;

            playlist.levels ??= new List<OnlineZeeplevel>();
            playlist.amountOfLevels = playlist.levels.Count;
            return playlist;
        }
    }
}
