using System;
using BepInEx.Logging;
using ZeepSDK.Utilities;

namespace ZeepSDK.Level;

/// <summary>
/// Reads the legacy <c>level.zeepHash</c> from v15 JSON level data whose non-finite numbers are already normalised.
/// Returns false when the JSON deserialises to nothing; <paramref name="zeepHash"/> is null when the
/// level has no <c>level</c> object. May throw when the JSON cannot be deserialised.
/// </summary>
internal delegate bool V15JsonZeepHashReader(string json, out string zeepHash);

/// <summary>
/// The game-free facts about a level that decide how it is fingerprinted.
/// </summary>
internal sealed class LevelFingerprintInput
{
    /// <param name="useV15Data">The level's v15 flag, read after the game re-checked its data format.</param>
    /// <param name="isAdventure">Whether the level is an adventure level, identified by its UID.</param>
    /// <param name="uid">The level's UID.</param>
    /// <param name="readV15Data">Reads the v15 data: JSON, or CSV text with LF or CRLF line endings.</param>
    /// <param name="readOldCsvLines">Reads the old CSV data as lines.</param>
    internal LevelFingerprintInput(
        bool useV15Data,
        bool isAdventure,
        string uid,
        Func<string> readV15Data,
        Func<string[]> readOldCsvLines)
    {
        UseV15Data = useV15Data;
        IsAdventure = isAdventure;
        Uid = uid;
        ReadV15Data = readV15Data ?? throw new ArgumentNullException(nameof(readV15Data));
        ReadOldCsvLines = readOldCsvLines ?? throw new ArgumentNullException(nameof(readOldCsvLines));
    }

    internal bool UseV15Data { get; }
    internal bool IsAdventure { get; }
    internal string Uid { get; }
    internal Func<string> ReadV15Data { get; }
    internal Func<string[]> ReadOldCsvLines { get; }
}

/// <summary>
/// Both fingerprints of one level. Either can be null when the level cannot be hashed.
/// </summary>
internal sealed class LevelFingerprints
{
    internal LevelFingerprints(string legacyHash, LevelHashV2 hashV2)
    {
        LegacyHash = legacyHash;
        HashV2 = hashV2;
    }

    /// <summary>The legacy hash: SHA1 of CSV data, <c>level.zeepHash</c> of JSON data, or the UID of an adventure level.</summary>
    internal string LegacyHash { get; }

    /// <summary>The XXH128 content hash, paired with <see cref="LegacyHash"/>. Null when the legacy hash is null or empty.</summary>
    internal LevelHashV2 HashV2 { get; }
}

/// <summary>
/// Computes the legacy hash and the V2 hash of a level from one format decision.
/// These hashes identify levels across services, so their output must never change for existing levels.
/// </summary>
internal sealed class LevelFingerprint
{
    private const string WinSeparator = "\r\n";
    private const string UnixSeparator = "\n";

    private static readonly ManualLogSource _logger = LoggerFactory.GetLogger(typeof(LevelFingerprint));

    private readonly V15JsonZeepHashReader _readZeepHash;

    internal LevelFingerprint(V15JsonZeepHashReader readZeepHash)
    {
        _readZeepHash = readZeepHash ?? throw new ArgumentNullException(nameof(readZeepHash));
    }

    /// <summary>Computes only the legacy hash.</summary>
    internal string ComputeLegacyHash(LevelFingerprintInput level)
    {
        return ComputeLegacyHash(level, out _);
    }

    /// <summary>Computes the legacy hash and the V2 hash. A V2 failure never loses the legacy hash.</summary>
    internal LevelFingerprints Compute(LevelFingerprintInput level)
    {
        string legacyHash = ComputeLegacyHash(level, out LevelData legacyData);
        if (string.IsNullOrEmpty(legacyHash))
            return new LevelFingerprints(legacyHash, null);

        return new LevelFingerprints(legacyHash, ComputeHashV2(level, legacyData, legacyHash));
    }

    /// <summary>
    /// The format decision: the v15 data when the level is flagged v15 or is an adventure level, the old CSV
    /// lines otherwise. The v15 data is JSON when it starts with <c>{</c>, CSV text otherwise.
    /// </summary>
    private static bool ReadsV15Data(LevelFingerprintInput level)
    {
        return level.UseV15Data || level.IsAdventure;
    }

    /// <summary>
    /// The data the legacy hash reads. It matches <see cref="ReadsV15Data"/> for every non-adventure level.
    /// An adventure level's legacy hash is its UID, and this data only gates whether it gets one. That gate
    /// ignores the adventure flag, so an adventure level without the v15 flag is gated on its old CSV lines
    /// while its V2 hash reads its v15 data. Kept as is because changing it would change existing hashes.
    /// </summary>
    private static bool LegacyReadsV15Data(LevelFingerprintInput level)
    {
        return level.UseV15Data;
    }

    private string ComputeLegacyHash(LevelFingerprintInput level, out LevelData data)
    {
        data = null;
        try
        {
            data = LevelData.Read(level, LegacyReadsV15Data(level));
            switch (data.Format)
            {
                case LevelDataFormat.Json:
                    string normalizedJson = LevelHashV2Calculator.NormalizeNonFiniteJsonNumbers(data.Json);
                    if (!_readZeepHash(normalizedJson, out string zeepHash))
                        return null;
                    return level.IsAdventure ? level.Uid : zeepHash;
                case LevelDataFormat.Csv:
                    CsvZeepLevel csvLevel = data.ParseCsv();
                    if (csvLevel == null)
                        return null;
                    return level.IsAdventure ? level.Uid : csvLevel.CalculateHash();
                default:
                    return null;
            }
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to calculate level hash");
            _logger.LogError(e);
            return null;
        }
    }

    private static LevelHashV2 ComputeHashV2(LevelFingerprintInput level, LevelData legacyData, string zeepHash)
    {
        try
        {
            bool readsV15Data = ReadsV15Data(level);
            LevelData data = readsV15Data == LegacyReadsV15Data(level)
                ? legacyData
                : LevelData.Read(level, readsV15Data);

            return data.Format switch
            {
                LevelDataFormat.Json => new LevelHashV2
                {
                    Hash = LevelHashV2Calculator.CalculateJsonXxHash(data.Json),
                    ZeepHash = zeepHash
                },
                LevelDataFormat.Csv => new LevelHashV2
                {
                    Hash = data.ParseCsv()?.CalculateXxHash(),
                    ZeepHash = zeepHash
                },
                _ => null
            };
        }
        catch (Exception e)
        {
            _logger.LogError("Failed to calculate level hash V2");
            _logger.LogError(e);
            return null;
        }
    }

    private enum LevelDataFormat
    {
        Missing,
        Json,
        Csv
    }

    private sealed class LevelData
    {
        private readonly string[] _csvLines;
        private bool _parsed;
        private CsvZeepLevel _csvLevel;

        private LevelData(LevelDataFormat format, string json, string[] csvLines)
        {
            Format = format;
            Json = json;
            _csvLines = csvLines;
        }

        public LevelDataFormat Format { get; }
        public string Json { get; }

        public static LevelData Read(LevelFingerprintInput level, bool readV15Data)
        {
            return readV15Data
                ? FromV15Data(level.ReadV15Data())
                : FromOldCsvLines(level.ReadOldCsvLines());
        }

        public CsvZeepLevel ParseCsv()
        {
            if (!_parsed)
            {
                _csvLevel = CsvZeepLevelParser.Parse(_csvLines);
                _parsed = true;
            }

            return _csvLevel;
        }

        private static LevelData FromV15Data(string v15Data)
        {
            if (string.IsNullOrEmpty(v15Data))
                return new LevelData(LevelDataFormat.Missing, null, null);

            if (v15Data.StartsWith("{"))
                return new LevelData(LevelDataFormat.Json, v15Data, null);

            string[] lines = v15Data.Contains(WinSeparator)
                ? v15Data.Split(WinSeparator)
                : v15Data.Split(UnixSeparator);
            return new LevelData(LevelDataFormat.Csv, null, lines);
        }

        private static LevelData FromOldCsvLines(string[] lines)
        {
            return lines == null
                ? new LevelData(LevelDataFormat.Missing, null, null)
                : new LevelData(LevelDataFormat.Csv, null, lines);
        }
    }
}
