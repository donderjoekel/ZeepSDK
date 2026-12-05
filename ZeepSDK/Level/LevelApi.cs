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
    private static readonly LevelFingerprint _fingerprint = new(ReadV15JsonZeepHash);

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
        LevelFingerprints fingerprints = ComputeFingerprints(instance.GlobalLevel);
        CurrentHash = fingerprints?.LegacyHash;
        CurrentHashV2 = fingerprints?.HashV2;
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
        return ComputeFingerprints(levelScriptableObject)?.HashV2;
    }

    /// <summary>
    /// Creates a hash that is unique to this level
    /// </summary>
    /// <param name="levelScriptableObject">The level to hash</param>
    [GenerateFunction]
    public static string GetLevelHash(LevelScriptableObject levelScriptableObject)
    {
        LevelFingerprintInput input = CreateFingerprintInput(levelScriptableObject);
        return input == null ? null : _fingerprint.ComputeLegacyHash(input);
    }

    private static LevelFingerprints ComputeFingerprints(LevelScriptableObject levelScriptableObject)
    {
        LevelFingerprintInput input = CreateFingerprintInput(levelScriptableObject);
        return input == null ? null : _fingerprint.Compute(input);
    }

    private static LevelFingerprintInput CreateFingerprintInput(LevelScriptableObject levelScriptableObject)
    {
        try
        {
            levelScriptableObject.ForceCheckIfOldOrNewData();
            return new LevelFingerprintInput(
                levelScriptableObject.useLevelV15Data,
                levelScriptableObject.UseAvonturenLevel || levelScriptableObject.IsAdventureLevel,
                levelScriptableObject.UID,
                () => levelScriptableObject.GetV15LevelData(),
                () => levelScriptableObject.GetOldLevelData());
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to read level for hashing");
            _logger.LogError(e);
            return null;
        }
    }

    private static bool ReadV15JsonZeepHash(string json, out string zeepHash)
    {
        v15LevelJSON v15LevelJson = JsonConvert.DeserializeObject<v15LevelJSON>(json);
        zeepHash = v15LevelJson?.level?.zeepHash;
        return v15LevelJson != null;
    }
}
