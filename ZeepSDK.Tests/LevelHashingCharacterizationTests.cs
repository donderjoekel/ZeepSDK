using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using ZeepSDK.Level;
using ZeepSDK.Tests.Oracle;

namespace ZeepSDK.Tests;

/// <summary>
/// Pins what the pre-LevelHasher LevelApi branching (see <see cref="LevelHashingOracle"/>) returns for each
/// kind of level, so the refactor can be checked against concrete values as well as against the oracle.
/// </summary>
public class LevelHashingCharacterizationTests
{
    internal const string Uid = "level-uid";
    private const string MinimalJson =
        @"{""level"":{""UID"":""uid-json"",""zeepHash"":""json-zeep-hash""},""blox"":[{""i"":1609,""z"":1}]}";

    private static readonly string FixtureDirectory =
        Path.Combine(AppContext.BaseDirectory, "testdata", "legacy-hash");

    internal sealed record Vector(string File, string Format, string ZeepHash, string Xxh128)
    {
        public string Path => System.IO.Path.Combine(FixtureDirectory, File);
        public string[] Lines => System.IO.File.ReadAllLines(Path);
        public string LfText => System.IO.File.ReadAllText(Path).Replace("\r\n", "\n");
        public string CrLfText => LfText.Replace("\n", "\r\n");
        public override string ToString() => File;
    }

    internal static IEnumerable<Vector> AllVectors()
    {
        return File.ReadAllLines(Path.Combine(FixtureDirectory, "vectors.csv"))
            .Skip(1)
            .Select(line => line.Split(','))
            .Select(values => new Vector(values[0], values[1], values[2], values[4]));
    }

    public static IEnumerable<object[]> CsvVectors() =>
        AllVectors().Where(vector => vector.Format == "csv").Select(vector => new object[] { vector.File });

    public static IEnumerable<object[]> JsonVectors() =>
        AllVectors().Where(vector => vector.Format == "json").Select(vector => new object[] { vector.File });

    internal static Vector Find(string file) => AllVectors().Single(vector => vector.File == file);

    internal static LevelScriptableObject OldLevel(string[] lines, bool adventure = false) =>
        new() { useLevelV15Data = false, IsAdventureLevel = adventure, UID = Uid, OldLevelData = lines };

    internal static LevelScriptableObject V15Level(string data, bool adventure = false, bool avonturen = false) =>
        new()
        {
            useLevelV15Data = true, IsAdventureLevel = adventure, UseAvonturenLevel = avonturen, UID = Uid,
            V15LevelData = data
        };

    [Theory]
    [MemberData(nameof(CsvVectors))]
    public void OldCsvDataHashesToGoldenVector(string file)
    {
        Vector vector = Find(file);
        LevelScriptableObject level = OldLevel(vector.Lines);

        Assert.Equal(vector.ZeepHash, LevelHashingOracle.GetLevelHash(level));
        LevelHashV2 v2 = LevelHashingOracle.GetLevelHashV2(level);
        Assert.Equal(vector.ZeepHash, v2.ZeepHash);
        Assert.Equal(vector.Xxh128, v2.Hash);
    }

    [Theory]
    [MemberData(nameof(CsvVectors))]
    public void V15CsvDataHashesToGoldenVectorWithLfAndCrLf(string file)
    {
        Vector vector = Find(file);
        foreach (string text in new[] { vector.LfText, vector.CrLfText })
        {
            LevelScriptableObject level = V15Level(text);

            Assert.Equal(vector.ZeepHash, LevelHashingOracle.GetLevelHash(level));
            LevelHashV2 v2 = LevelHashingOracle.GetLevelHashV2(level);
            Assert.Equal(vector.ZeepHash, v2.ZeepHash);
            Assert.Equal(vector.Xxh128, v2.Hash);
        }
    }

    [Theory]
    [MemberData(nameof(JsonVectors))]
    public void V15JsonDataUsesEmbeddedZeepHashAndCanonicalXxHash(string file)
    {
        Vector vector = Find(file);
        LevelScriptableObject level = V15Level(File.ReadAllText(vector.Path));

        Assert.Equal(vector.ZeepHash, LevelHashingOracle.GetLevelHash(level));
        LevelHashV2 v2 = LevelHashingOracle.GetLevelHashV2(level);
        Assert.Equal(vector.ZeepHash, v2.ZeepHash);
        Assert.Equal(vector.Xxh128, v2.Hash);
    }

    [Fact]
    public void AdventureShortcutReturnsUidInEveryBranch()
    {
        Vector csv = Find("small.zeeplevel");
        Vector json = Find("skull-island.zeeplevel");

        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(V15Level(File.ReadAllText(json.Path), adventure: true)));
        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(V15Level(File.ReadAllText(json.Path), avonturen: true)));
        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(V15Level(csv.LfText, adventure: true)));
        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(V15Level(csv.CrLfText, avonturen: true)));
        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(OldLevel(csv.Lines, adventure: true)));

        LevelHashV2 jsonV2 = LevelHashingOracle.GetLevelHashV2(V15Level(File.ReadAllText(json.Path), adventure: true));
        Assert.Equal(Uid, jsonV2.ZeepHash);
        Assert.Equal(json.Xxh128, jsonV2.Hash);

        LevelHashV2 csvV2 = LevelHashingOracle.GetLevelHashV2(V15Level(csv.LfText, adventure: true));
        Assert.Equal(Uid, csvV2.ZeepHash);
        Assert.Equal(csv.Xxh128, csvV2.Hash);
    }

    [Fact]
    public void AdventureShortcutNeedsAParsableLevel()
    {
        Assert.Null(LevelHashingOracle.GetLevelHash(V15Level("not a level", adventure: true)));
        Assert.Null(LevelHashingOracle.GetLevelHash(V15Level("{not json", adventure: true)));
        Assert.Null(LevelHashingOracle.GetLevelHash(OldLevel(new[] { "garbage" }, adventure: true)));
        // JSON without a level object still counts as parsed for the shortcut.
        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(V15Level("{}", adventure: true)));
    }

    [Fact]
    public void AdventureWithOldDataTakesZeepHashFromOldDataButV2FromV15Data()
    {
        Vector csv = Find("small.zeeplevel");
        Vector json = Find("skull-island.zeeplevel");

        LevelScriptableObject jsonLevel = OldLevel(csv.Lines, adventure: true);
        jsonLevel.V15LevelData = File.ReadAllText(json.Path);
        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(jsonLevel));
        LevelHashV2 v2 = LevelHashingOracle.GetLevelHashV2(jsonLevel);
        Assert.Equal(Uid, v2.ZeepHash);
        Assert.Equal(json.Xxh128, v2.Hash);

        LevelScriptableObject noV15 = OldLevel(csv.Lines, adventure: true);
        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(noV15));
        Assert.Null(LevelHashingOracle.GetLevelHashV2(noV15));

        LevelScriptableObject garbageV15 = OldLevel(csv.Lines, adventure: true);
        garbageV15.V15LevelData = "garbage";
        LevelHashV2 garbageV2 = LevelHashingOracle.GetLevelHashV2(garbageV15);
        Assert.Equal(Uid, garbageV2.ZeepHash);
        Assert.Null(garbageV2.Hash);
    }

    [Fact]
    public void GetLevelHashDoesNotReadV15DataForOldLevels()
    {
        LevelScriptableObject level = OldLevel(Find("small.zeeplevel").Lines, adventure: true);

        LevelHashingOracle.GetLevelHash(level);

        Assert.Equal(0, level.V15Reads);
        Assert.Equal(1, level.OldReads);
    }

    [Fact]
    public void MissingEmptyAndGarbageDataHashToNull()
    {
        Assert.Null(LevelHashingOracle.GetLevelHash(null));
        Assert.Null(LevelHashingOracle.GetLevelHashV2(null));

        foreach (LevelScriptableObject level in new[]
                 {
                     V15Level(null), V15Level(""), V15Level("null"), V15Level("garbage"),
                     V15Level("{}"), V15Level("{not json"), V15Level(@"{""level"":null}"),
                     OldLevel(null), OldLevel(Array.Empty<string>()), OldLevel(new[] { "garbage" })
                 })
        {
            Assert.Null(LevelHashingOracle.GetLevelHash(level));
            Assert.Null(LevelHashingOracle.GetLevelHashV2(level));
        }
    }

    [Fact]
    public void JsonWithoutBlocksKeepsZeepHashButHasNoV2()
    {
        LevelScriptableObject level = V15Level(@"{""level"":{""zeepHash"":""abc""}}");

        Assert.Equal("abc", LevelHashingOracle.GetLevelHash(level));
        Assert.Null(LevelHashingOracle.GetLevelHashV2(level));
    }

    [Fact]
    public void AdventureJsonWithNullLevelHasNoV2()
    {
        // Canonical JSON hashing also reads level.zeepHash, which throws on a JSON null level.
        LevelScriptableObject level = V15Level(@"{""level"":null,""blox"":[]}", adventure: true);

        Assert.Equal(Uid, LevelHashingOracle.GetLevelHash(level));
        Assert.Null(LevelHashingOracle.GetLevelHashV2(level));
    }

    [Fact]
    public void JsonWithEmptyZeepHashHasNoV2()
    {
        LevelScriptableObject level = V15Level(MinimalJson.Replace("json-zeep-hash", ""));

        Assert.Equal("", LevelHashingOracle.GetLevelHash(level));
        Assert.Null(LevelHashingOracle.GetLevelHashV2(level));
    }

    [Fact]
    public void JsonNonFiniteNumbersAreNormalizedBeforeReadingZeepHash()
    {
        LevelScriptableObject level = V15Level(MinimalJson.Replace(@"""z"":1", @"""z"":NaN"));

        Assert.Equal("json-zeep-hash", LevelHashingOracle.GetLevelHash(level));
        Assert.NotNull(LevelHashingOracle.GetLevelHashV2(level).Hash);
    }
}
