using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using BepInEx.Logging;
using ZeepkistNetworking;
using ZeepSDK.Utilities;

namespace ZeepSDK.Playlist;

internal class PlaylistEditor : IPlaylistEditor
{
    private static readonly ManualLogSource logger = LoggerFactory.GetLogger(typeof(PlaylistEditor));

    private readonly PlaylistSaveJSON playlist;
    private readonly PlaylistStore<PlaylistSaveJSON> store;

    public string Name
    {
        get => playlist.name;
        set => playlist.name = value;
    }

    public bool Shuffle
    {
        get => playlist.shufflePlaylist;
        set => playlist.shufflePlaylist = value;
    }

    public double RoundLength
    {
        get => playlist.roundLength;
        set => playlist.roundLength = value;
    }

    public IReadOnlyList<OnlineZeeplevel> Levels
        => new ReadOnlyCollection<OnlineZeeplevel>(playlist.levels);

    public PlaylistEditor(PlaylistSaveJSON playlist, PlaylistStore<PlaylistSaveJSON> store)
    {
        this.playlist = playlist ?? throw new ArgumentNullException(nameof(playlist));
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.playlist.levels ??= new List<OnlineZeeplevel>();
        this.playlist.amountOfLevels = this.playlist.levels.Count;
    }

    public void AddLevel(string uid, string author, string name, ulong workshopId, bool allowDuplicate = false)
    {
        AddLevel(new OnlineZeeplevel
            {
                Author = author,
                UID = uid,
                Name = name,
                WorkshopID = workshopId
            },
            allowDuplicate);
    }

    public void AddLevel(LevelScriptableObject level, bool allowDuplicate = false)
    {
        AddLevel(new OnlineZeeplevel
            {
                Author = level.Author,
                Name = level.Name,
                UID = level.UID,
                WorkshopID = level.WorkshopID
            },
            allowDuplicate);
    }

    public void AddLevel(OnlineZeeplevel level, bool allowDuplicate = false)
    {
        if (level == null)
            throw new ArgumentNullException(nameof(level));
        if (playlist.levels.Any(x => x.UID == level.UID) && !allowDuplicate)
            return;

        playlist.levels.Add(level);
        playlist.amountOfLevels = playlist.levels.Count;
    }

    public void Save()
    {
        playlist.amountOfLevels = playlist.levels.Count;

        try
        {
            store.Save(playlist);
        }
        catch (Exception e)
        {
            logger.LogError("Failed to save playlist: " + e);
        }
    }
}
