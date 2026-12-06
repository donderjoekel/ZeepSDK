using System;
using BepInEx.Logging;
using JetBrains.Annotations;
using Newtonsoft.Json;
using ZeepSDK.Level.Patches;
using ZeepSDK.Scripting.Attributes;
using ZeepSDK.Utilities;

namespace ZeepSDK.Level;

/// <summary>
/// An API for interacting with levels
/// </summary>
[PublicAPI]
public static class LevelApi
{
    private static readonly ManualLogSource _logger = LoggerFactory.GetLogger(typeof(LevelApi));
    private static readonly LevelHasher _hasher = new(ReadJsonZeepHash);

    /// <summary>
    /// The hash of the current level
    /// </summary>
    [GenerateProperty]
    public static string CurrentHash { get; private set; }

    /// <summary>
    /// The trusted V2 hash of the current level
    /// </summary>
    [GenerateProperty]
    public static LevelHashV2 CurrentHashV2 { get; private set; }

    /// <summary>
    /// Gets the current level that is being played
    /// </summary>
    [GenerateProperty]
    public static LevelScriptableObject CurrentLevel => GetLevelFromLoader();

    internal static void Initialize()
    {
        SetupGame_FinishLoading.FinishLoading -= FinishLoading;
        SetupGame_FinishLoading.FinishLoading += FinishLoading;
    }

    internal static void Shutdown()
    {
        SetupGame_FinishLoading.FinishLoading -= FinishLoading;
    }

    private static void FinishLoading(SetupGame instance)
    {
        LevelScriptableObject level = instance.GlobalLevel;
        try
        {
            LevelHashes hashes = _hasher.Hash(CreateSource(level));
            CurrentHash = hashes.ZeepHash;
            CurrentHashV2 = hashes.HashV2;
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to calculate level hashes");
            _logger.LogError(e);
            // The zeepHash alone may still succeed when only the V2 hash failed.
            CurrentHash = GetLevelHash(level);
            CurrentHashV2 = null;
        }
    }

    private static LevelScriptableObject GetLevelFromLoader()
    {
        if (PlayerManager.Instance == null)
            return null;
        if (PlayerManager.Instance.loader == null)
            return null;
        if (PlayerManager.Instance.loader.GlobalLevel == null)
            return null;

        return PlayerManager.Instance.loader.GlobalLevel;
    }

    /// <summary>
    /// Creates a trusted content hash and legacy zeepHash for this level
    /// </summary>
    /// <param name="levelScriptableObject">The level to hash</param>
    [GenerateFunction]
    public static LevelHashV2 GetLevelHashV2(LevelScriptableObject levelScriptableObject)
    {
        try
        {
            return _hasher.Hash(CreateSource(levelScriptableObject)).HashV2;
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to calculate level hash V2");
            _logger.LogError(e);
            return null;
        }
    }

    /// <summary>
    /// Creates a hash that is unique to this level
    /// </summary>
    /// <param name="levelScriptableObject">The level to hash</param>
    [GenerateFunction]
    public static string GetLevelHash(LevelScriptableObject levelScriptableObject)
    {
        try
        {
            return _hasher.ZeepHash(CreateSource(levelScriptableObject));
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to calculate level hash");
            _logger.LogError(e);
            return null;
        }
    }

    private static LevelSource CreateSource(LevelScriptableObject levelScriptableObject)
    {
        levelScriptableObject.ForceCheckIfOldOrNewData();
        return new LevelSource(
            levelScriptableObject.useLevelV15Data,
            levelScriptableObject.UseAvonturenLevel || levelScriptableObject.IsAdventureLevel,
            levelScriptableObject.UID,
            () => levelScriptableObject.GetV15LevelData(),
            () => levelScriptableObject.GetOldLevelData());
    }

    private static string ReadJsonZeepHash(string json)
    {
        v15LevelJSON v15LevelJson = JsonConvert.DeserializeObject<v15LevelJSON>(json)
                                    ?? throw new JsonSerializationException("Level JSON deserialized to null");
        return v15LevelJson.level?.zeepHash;
    }
}
