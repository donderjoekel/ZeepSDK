using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using ZeepSDK.Level;

namespace ZeepSDK.Tests.Oracle;

/**
 * Frozen copy of the level hashing branches as they were in LevelApi and
 * LevelHashV2Calculator before LevelHasher existed (main at b583a85).
 *
 * The method bodies below are copied verbatim; only the game types are
 * replaced by the fakes at the bottom of this file, which expose the same
 * member names. Tests compare LevelHasher against this oracle so hash
 * compatibility is proven rather than assumed. Do not "fix" this file: it is
 * the reference for what persisted hashes look like.
 *
 * The canonical JSON XXH128 (LevelHashV2Calculator.CalculateJsonXxHash) and the
 * CSV parser/hashes are shared with production rather than copied; the golden
 * vectors in LegacyHashCompatibilityTests and the concrete expectations in
 * LevelHashingCharacterizationTests pin those.
 */
internal static class LevelHashingOracle
{
    private static readonly OracleLogger _logger = new();

    // --- LevelApi.GetLevelHashV2 (verbatim) ---
    public static LevelHashV2 GetLevelHashV2(LevelScriptableObject levelScriptableObject)
    {
        try
        {
            string zeepHash = GetLevelHash(levelScriptableObject);
            if (string.IsNullOrEmpty(zeepHash))
                return null;

            levelScriptableObject.ForceCheckIfOldOrNewData();
            bool useV15LevelData = levelScriptableObject.useLevelV15Data ||
                                   levelScriptableObject.UseAvonturenLevel ||
                                   levelScriptableObject.IsAdventureLevel;

            return useV15LevelData
                ? Calculate(levelScriptableObject.GetV15LevelData(), zeepHash)
                : CalculateCsv(levelScriptableObject.GetOldLevelData(), zeepHash);
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to calculate level hash V2");
            _logger.LogError(e);
            return null;
        }
    }

    // --- LevelApi.GetLevelHash (verbatim) ---
    public static string GetLevelHash(LevelScriptableObject levelScriptableObject)
    {
        try
        {
            const string winSeparator = "\r\n";
            const string unixSeparator = "\n";

            levelScriptableObject.ForceCheckIfOldOrNewData();

            CsvZeepLevel csvZeepLevel;

            if (levelScriptableObject.useLevelV15Data)
            {
                string v15LevelData = levelScriptableObject.GetV15LevelData();

                if (v15LevelData.StartsWith("{"))
                {
                    v15LevelJSON v15LevelJson = JsonConvert.DeserializeObject<v15LevelJSON>(
                        LevelHashV2Calculator.NormalizeNonFiniteJsonNumbers(v15LevelData));
                    if (v15LevelJson != null && (levelScriptableObject.UseAvonturenLevel || levelScriptableObject.IsAdventureLevel))
                        return levelScriptableObject.UID;
                    return v15LevelJson.level.zeepHash;
                }

                csvZeepLevel = CsvZeepLevelParser.Parse(
                    v15LevelData.Contains(winSeparator)
                        ? v15LevelData.Split(winSeparator)
                        : v15LevelData.Split(unixSeparator));
            }
            else
            {
                csvZeepLevel = CsvZeepLevelParser.Parse(levelScriptableObject.GetOldLevelData());
            }

            if (csvZeepLevel != null && (levelScriptableObject.UseAvonturenLevel || levelScriptableObject.IsAdventureLevel))
                return levelScriptableObject.UID;

            return csvZeepLevel?.CalculateHash();
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to calculate level hash");
            _logger.LogError(e);
            return null;
        }
    }

    // --- LevelHashV2Calculator.Calculate / CalculateCsv (verbatim) ---
    private const string WinSeparator = "\r\n";
    private const string UnixSeparator = "\n";

    internal static LevelHashV2 Calculate(string levelData, string zeepHash)
    {
        if (string.IsNullOrEmpty(levelData) || string.IsNullOrEmpty(zeepHash))
            return null;

        if (levelData.StartsWith("{"))
            return new LevelHashV2 { Hash = LevelHashV2Calculator.CalculateJsonXxHash(levelData), ZeepHash = zeepHash };

        return CalculateCsv(levelData, zeepHash);
    }

    internal static LevelHashV2 CalculateCsv(IEnumerable<string> csvLevelData, string zeepHash)
    {
        if (csvLevelData == null || string.IsNullOrEmpty(zeepHash))
            return null;

        CsvZeepLevel csvZeepLevel = CsvZeepLevelParser.Parse(csvLevelData.ToArray());
        return new LevelHashV2 { Hash = csvZeepLevel?.CalculateXxHash(), ZeepHash = zeepHash };
    }

    internal static LevelHashV2 CalculateCsv(string csvLevelData, string zeepHash)
    {
        if (string.IsNullOrEmpty(csvLevelData) || string.IsNullOrEmpty(zeepHash))
            return null;

        CsvZeepLevel csvZeepLevel = CsvZeepLevelParser.Parse(
            csvLevelData.Contains(WinSeparator)
                ? csvLevelData.Split(WinSeparator)
                : csvLevelData.Split(UnixSeparator));
        return new LevelHashV2 { Hash = csvZeepLevel?.CalculateXxHash(), ZeepHash = zeepHash };
    }

    private sealed class OracleLogger
    {
        public void LogError(object value)
        {
        }
    }
}

/// <summary>
/// Stand-in for the game's LevelScriptableObject with the members the hashing code touches.
/// </summary>
internal sealed class LevelScriptableObject
{
    public bool useLevelV15Data;
    public bool UseAvonturenLevel;
    public bool IsAdventureLevel;
    public string UID;
    public string V15LevelData;
    public string[] OldLevelData;
    public int V15Reads;
    public int OldReads;

    public void ForceCheckIfOldOrNewData()
    {
    }

    public string GetV15LevelData()
    {
        V15Reads++;
        return V15LevelData;
    }

    public string[] GetOldLevelData()
    {
        OldReads++;
        return OldLevelData;
    }
}

/// <summary>
/// Stand-in for the game's v15LevelJSON; only <c>level.zeepHash</c> is read by the hashing code.
/// </summary>
#pragma warning disable IDE1006
internal sealed class v15LevelJSON
{
    public LevelDataObject level { get; set; }
}

internal sealed class LevelDataObject
{
    public string zeepHash { get; set; }
}
#pragma warning restore IDE1006
