using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Xunit;
using ZeepSDK.Level;

namespace ZeepSDK.Tests;

/// <summary>
/// Routing tests for the level fingerprint module: which data each hash reads for every combination of
/// the v15 flag, the adventure flag and the stored data format. Expected hashes come from the golden
/// vectors in testdata/legacy-hash/vectors.csv, which must never change.
/// </summary>
public class LevelFingerprintTests
{
    private const string Uid = "adventure-uid";

    // zsl-2026-02-a-colorful-valley.zeeplevel (JSON)
    private const string JsonZeepHash = "CB3C7137612FD1A2166402485271FFA34839B694-3";
    private const string JsonXxHash = "6DA2B5AD5388B378E40D407796B5688F";

    // small.zeeplevel (CSV)
    private const string CsvZeepHash = "EA72C16EB4B34FED03D4B8D23FF788B0457F61A6";
    private const string CsvXxHash = "63C36AE1873BE9F386E6FD422DFFEA16";

    // duplicate-blocks.zeeplevel (CSV)
    private const string OtherCsvXxHash = "152D20A5C774BAB6757F0357CFAAAA6B";

    private static readonly string FixtureDirectory =
        Path.Combine(AppContext.BaseDirectory, "testdata", "legacy-hash");

    private static string Json => File.ReadAllText(Path.Combine(FixtureDirectory, "zsl-2026-02-a-colorful-valley.zeeplevel"));
    private static string CsvText => File.ReadAllText(Path.Combine(FixtureDirectory, "small.zeeplevel"));
    private static string[] CsvLines => File.ReadAllLines(Path.Combine(FixtureDirectory, "small.zeeplevel"));
    private static string OtherCsvText => File.ReadAllText(Path.Combine(FixtureDirectory, "duplicate-blocks.zeeplevel"));

    internal static readonly LevelFingerprint Fingerprint = new(ReadZeepHash);

    internal static bool ReadZeepHash(string json, out string zeepHash)
    {
        JsonHeader header = JsonConvert.DeserializeObject<JsonHeader>(json);
        zeepHash = header?.level?.zeepHash;
        return header != null;
    }

    internal static LevelFingerprintInput Input(
        bool useV15Data,
        bool isAdventure,
        string v15Data,
        string[] oldCsvLines,
        string uid = Uid)
    {
        return new LevelFingerprintInput(useV15Data, isAdventure, uid, () => v15Data, () => oldCsvLines);
    }

    public static IEnumerable<object[]> RoutingMatrix()
    {
        // useV15, adventure, v15 data, old CSV lines, expected legacy, expected V2 hash, expected V2 zeepHash
        // Flags agree with the stored format.
        yield return new object[] { "json, v15", true, false, Json, null, JsonZeepHash, JsonXxHash, JsonZeepHash };
        yield return new object[] { "json, v15, adventure", true, true, Json, null, Uid, JsonXxHash, Uid };
        yield return new object[] { "csv in v15", true, false, CsvText, null, CsvZeepHash, CsvXxHash, CsvZeepHash };
        yield return new object[] { "csv in v15, adventure", true, true, CsvText, null, Uid, CsvXxHash, Uid };
        yield return new object[] { "old csv", false, false, null, CsvLines, CsvZeepHash, CsvXxHash, CsvZeepHash };

        // The unused data source is ignored.
        yield return new object[] { "json, v15, old csv present", true, false, Json, CsvLines, JsonZeepHash, JsonXxHash, JsonZeepHash };
        yield return new object[] { "old csv, json present", false, false, Json, CsvLines, CsvZeepHash, CsvXxHash, CsvZeepHash };

        // Adventure level without the v15 flag: the legacy hash (the UID) is gated on the old CSV parsing,
        // while the V2 hash reads the v15 data. Pinned as today's behaviour.
        yield return new object[] { "adventure, old csv, json in v15", false, true, Json, CsvLines, Uid, JsonXxHash, Uid };
        yield return new object[] { "adventure, old csv, csv in v15", false, true, OtherCsvText, CsvLines, Uid, OtherCsvXxHash, Uid };
        yield return new object[] { "adventure, old csv, unparseable v15", false, true, "not,a level", CsvLines, Uid, null, Uid };
    }

    [Theory]
    [MemberData(nameof(RoutingMatrix))]
    public void RoutesEachFlagAndFormatCombination(
        string scenario,
        bool useV15Data,
        bool isAdventure,
        string v15Data,
        string[] oldCsvLines,
        string expectedLegacy,
        string expectedHash,
        string expectedZeepHash)
    {
        LevelFingerprintInput input = Input(useV15Data, isAdventure, v15Data, oldCsvLines);

        LevelFingerprints fingerprints = Fingerprint.Compute(input);

        Assert.True(expectedLegacy == fingerprints.LegacyHash, scenario);
        Assert.Equal(expectedLegacy, Fingerprint.ComputeLegacyHash(input));
        Assert.NotNull(fingerprints.HashV2);
        Assert.Equal(expectedHash, fingerprints.HashV2.Hash);
        Assert.Equal(expectedZeepHash, fingerprints.HashV2.ZeepHash);
    }

    [Fact]
    public void AdventureWithoutV15FlagAndMissingV15DataHasLegacyHashButNoV2Hash()
    {
        // Pinned: the legacy hash comes from the old CSV gate, the V2 hash reads the empty v15 data.
        LevelFingerprints fingerprints = Fingerprint.Compute(Input(false, true, null, CsvLines));

        Assert.Equal(Uid, fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Fact]
    public void AdventureWithoutV15FlagAndMissingOldCsvHasNoHashEvenWithValidJson()
    {
        // Pinned: a valid JSON adventure level is only hashed when its old CSV data also parses.
        LevelFingerprints fingerprints = Fingerprint.Compute(Input(false, true, Json, null));

        Assert.Null(fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(true, false, "")]
    [InlineData(true, true, null)]
    [InlineData(true, true, "")]
    [InlineData(true, false, "not,a level")]
    [InlineData(true, true, "not,a level")]
    public void MissingOrUnparseableV15DataHasNoHash(bool useV15Data, bool isAdventure, string v15Data)
    {
        LevelFingerprints fingerprints = Fingerprint.Compute(Input(useV15Data, isAdventure, v15Data, CsvLines));

        Assert.Null(fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrUnparseableOldCsvHasNoHash(bool isAdventure)
    {
        foreach (string[] lines in new[] { null, Array.Empty<string>(), new[] { "not,a level" } })
        {
            LevelFingerprints fingerprints = Fingerprint.Compute(Input(false, isAdventure, Json, lines));

            Assert.Null(fingerprints.LegacyHash);
            Assert.Null(fingerprints.HashV2);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JsonThatDeserialisesToNullHasNoHash(bool isAdventure)
    {
        LevelFingerprint fingerprint = new((string _, out string zeepHash) =>
        {
            zeepHash = null;
            return false;
        });

        LevelFingerprints fingerprints = fingerprint.Compute(Input(true, isAdventure, Json, null));

        Assert.Null(fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Fact]
    public void JsonWithoutLevelObjectHasNoHash()
    {
        string json = "{\"blox\":[]}";

        LevelFingerprints fingerprints = Fingerprint.Compute(Input(true, false, json, null));

        Assert.Null(fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Fact]
    public void AdventureJsonWithoutLevelObjectUsesUid()
    {
        string json = "{\"blox\":[]}";

        LevelFingerprints fingerprints = Fingerprint.Compute(Input(true, true, json, null));

        Assert.Equal(Uid, fingerprints.LegacyHash);
        Assert.Equal(Uid, fingerprints.HashV2.ZeepHash);
        Assert.NotNull(fingerprints.HashV2.Hash);
    }

    [Fact]
    public void JsonWithEmptyZeepHashHasEmptyLegacyHashAndNoV2Hash()
    {
        string json = "{\"level\":{\"zeepHash\":\"\"},\"blox\":[]}";

        LevelFingerprints fingerprints = Fingerprint.Compute(Input(true, false, json, null));

        Assert.Equal(string.Empty, fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Fact]
    public void AdventureWithoutUidHasNoV2Hash()
    {
        LevelFingerprints fingerprints = Fingerprint.Compute(Input(true, true, Json, null, uid: null));

        Assert.Null(fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Fact]
    public void JsonReaderFailureHasNoHash()
    {
        LevelFingerprint fingerprint = new((string _, out string _) => throw new JsonException("broken"));

        LevelFingerprints fingerprints = fingerprint.Compute(Input(true, false, Json, null));

        Assert.Null(fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Fact]
    public void JsonThatCannotBeCanonicalisedKeepsLegacyHashButHasNoV2Hash()
    {
        string json = "{\"level\":{\"zeepHash\":\"legacy\"}}";

        LevelFingerprints fingerprints = Fingerprint.Compute(Input(true, false, json, null));

        Assert.Equal("legacy", fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Fact]
    public void JsonNonFiniteNumbersAreNormalisedBeforeReadingZeepHash()
    {
        string seen = null;
        LevelFingerprint fingerprint = new((string json, out string zeepHash) =>
        {
            seen = json;
            return ReadZeepHash(json, out zeepHash);
        });
        string content = "{\"level\":{\"zeepHash\":\"legacy\"},\"medals\":{\"author\":NaN},\"blox\":[]}";

        Assert.Equal("legacy", fingerprint.ComputeLegacyHash(Input(true, false, content, null)));
        Assert.DoesNotContain("NaN", seen);
    }

    [Fact]
    public void OnlyReadsTheDataSourcesItNeeds()
    {
        Func<string> v15Throws = () => throw new InvalidOperationException("v15 data read");
        Func<string[]> oldThrows = () => throw new InvalidOperationException("old data read");

        LevelFingerprints v15 = Fingerprint.Compute(
            new LevelFingerprintInput(true, false, Uid, () => Json, oldThrows));
        LevelFingerprints old = Fingerprint.Compute(
            new LevelFingerprintInput(false, false, Uid, v15Throws, () => CsvLines));

        Assert.Equal(JsonZeepHash, v15.LegacyHash);
        Assert.Equal(CsvZeepHash, old.LegacyHash);
    }

    [Fact]
    public void V2FailureDoesNotLoseLegacyHash()
    {
        LevelFingerprints fingerprints = Fingerprint.Compute(
            new LevelFingerprintInput(false, true, Uid, () => throw new InvalidOperationException(), () => CsvLines));

        Assert.Equal(Uid, fingerprints.LegacyHash);
        Assert.Null(fingerprints.HashV2);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void CsvInV15DataHashesTheSameWithEitherLineEnding(string newline)
    {
        string content = string.Join(newline, CsvLines);

        LevelFingerprints fingerprints = Fingerprint.Compute(Input(true, false, content, null));

        Assert.Equal(CsvZeepHash, fingerprints.LegacyHash);
        Assert.Equal(CsvXxHash, fingerprints.HashV2.Hash);
    }

    private sealed class JsonHeader
    {
        [JsonProperty("level")] public JsonLevel level { get; set; }
    }

    private sealed class JsonLevel
    {
        [JsonProperty("zeepHash")] public string zeepHash { get; set; }
    }
}
