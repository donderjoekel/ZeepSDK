using System;

namespace ZeepSDK.Level;

/// <summary>
/// Computes a level's legacy zeepHash and V2 hash, reading and parsing each piece of level data once.
/// </summary>
/// <remarks>
/// Hash compatibility is the contract here: these values are persisted and compared by other services, so the
/// branching below reproduces the historical LevelApi results exactly, edge cases included.
/// <list type="bullet">
/// <item>V15 JSON: the zeepHash is the embedded <c>level.zeepHash</c>; V2 is the canonical JSON XXH128.</item>
/// <item>V15 CSV (CRLF or LF) and old CSV: the zeepHash is the SHA1 of the parsed level; V2 is its XXH128.</item>
/// <item>Adventure/Avonturen levels hash to their UID once their data parses, and always take V2 from V15 data,
/// even when the zeepHash came from old data.</item>
/// </list>
/// Unreadable JSON throws; missing or unparsable CSV data hashes to null.
/// </remarks>
internal sealed class LevelHasher
{
    private const string WinSeparator = "\r\n";
    private const string UnixSeparator = "\n";

    private readonly Func<string, string> _readJsonZeepHash;

    /// <param name="readJsonZeepHash">
    /// Reads <c>level.zeepHash</c> from V15 JSON whose non-finite numbers are already normalized. Returns null when
    /// there is no level object and throws when the text is not a readable level.
    /// </param>
    internal LevelHasher(Func<string, string> readJsonZeepHash)
    {
        _readJsonZeepHash = readJsonZeepHash ?? throw new ArgumentNullException(nameof(readJsonZeepHash));
    }

    /// <summary>
    /// Computes only the legacy zeepHash, reading only the data it is derived from.
    /// </summary>
    internal string ZeepHash(LevelSource source)
    {
        return ParseForZeepHash(source).ZeepHash;
    }

    /// <summary>
    /// Computes the legacy zeepHash and the V2 hash, reusing the parsed level for both where they share data.
    /// </summary>
    internal LevelHashes Hash(LevelSource source)
    {
        ParsedLevel parsed = ParseForZeepHash(source);
        if (string.IsNullOrEmpty(parsed.ZeepHash))
            return new LevelHashes(parsed.ZeepHash, null);

        return new LevelHashes(parsed.ZeepHash, HashV2(source, parsed));
    }

    private ParsedLevel ParseForZeepHash(LevelSource source)
    {
        if (!source.UseLevelV15Data)
            return FromCsv(source, null, ParseCsv(source.ReadOldData()));

        string v15Data = source.ReadV15Data();
        if (v15Data == null)
            return default;

        if (!IsJson(v15Data))
            return FromCsv(source, v15Data, ParseCsv(v15Data));

        string zeepHash = _readJsonZeepHash(LevelHashV2Calculator.NormalizeNonFiniteJsonNumbers(v15Data));
        return new ParsedLevel(source.IsAdventure ? source.Uid : zeepHash, v15Data, null);
    }

    private static ParsedLevel FromCsv(LevelSource source, string v15Data, CsvZeepLevel csvZeepLevel)
    {
        if (csvZeepLevel == null)
            return new ParsedLevel(null, v15Data, null);

        if (source.IsAdventure)
            return new ParsedLevel(source.Uid, v15Data, csvZeepLevel);

        // Keep the canonical bytes: the V2 hash of this same parse digests exactly the same input.
        byte[] canonicalBytes = CsvZeepLevel.CanonicalBytes(csvZeepLevel);
        return new ParsedLevel(CsvZeepLevel.Sha1Hex(canonicalBytes), v15Data, csvZeepLevel, canonicalBytes);
    }

    private static LevelHashV2 HashV2(LevelSource source, ParsedLevel parsed)
    {
        // Old (non-adventure) levels: the zeepHash was computed from this very parse.
        if (!source.UseLevelV15Data && !source.IsAdventure)
            return new LevelHashV2 { Hash = CsvXxHash(parsed), ZeepHash = parsed.ZeepHash };

        // Adventure levels always take V2 from V15 data; for old adventure levels that is a separate read.
        bool reuse = source.UseLevelV15Data;
        string v15Data = reuse ? parsed.V15Data : source.ReadV15Data();
        if (string.IsNullOrEmpty(v15Data))
            return null;

        if (IsJson(v15Data))
            return new LevelHashV2 { Hash = LevelHashV2Calculator.CalculateJsonXxHash(v15Data), ZeepHash = parsed.ZeepHash };

        if (reuse)
            return new LevelHashV2 { Hash = CsvXxHash(parsed), ZeepHash = parsed.ZeepHash };

        return new LevelHashV2 { Hash = ParseCsv(v15Data)?.CalculateXxHash(), ZeepHash = parsed.ZeepHash };
    }

    private static string CsvXxHash(ParsedLevel parsed)
    {
        return parsed.CanonicalCsvBytes != null
            ? CsvZeepLevel.XxHashHex(parsed.CanonicalCsvBytes)
            : parsed.CsvLevel.CalculateXxHash();
    }

    private static bool IsJson(string levelData)
    {
        return levelData.StartsWith("{");
    }

    private static CsvZeepLevel ParseCsv(string levelData)
    {
        return CsvZeepLevelParser.Parse(
            levelData.Contains(WinSeparator)
                ? levelData.Split(WinSeparator)
                : levelData.Split(UnixSeparator));
    }

    private static CsvZeepLevel ParseCsv(string[] lines)
    {
        return lines == null ? null : CsvZeepLevelParser.Parse(lines);
    }

    private readonly record struct ParsedLevel(
        string ZeepHash,
        string V15Data,
        CsvZeepLevel CsvLevel,
        byte[] CanonicalCsvBytes = null);
}
