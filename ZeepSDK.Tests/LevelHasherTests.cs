using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Xunit;
using ZeepSDK.Level;
using ZeepSDK.Tests.Oracle;
using static ZeepSDK.Tests.LevelHashingCharacterizationTests;

namespace ZeepSDK.Tests;

/// <summary>
/// Drives <see cref="LevelHasher"/> through its interface and proves it returns exactly what the
/// pre-refactor LevelApi returned (<see cref="LevelHashingOracle"/>), with LevelApi's catch-and-return-null
/// applied on top, for every fixture and every combination of level flags and data shapes.
/// </summary>
public class LevelHasherTests
{
    private const string MinimalJson =
        @"{""level"":{""UID"":""uid-json"",""zeepHash"":""json-zeep-hash""},""blox"":[{""i"":1609,""z"":1}]}";

    private static readonly LevelHasher Hasher = new(ReadJsonZeepHash);

    // Mirrors LevelApi's reader, with the oracle's stand-in v15LevelJSON in place of the game type.
    private static string ReadJsonZeepHash(string json)
    {
        v15LevelJSON level = JsonConvert.DeserializeObject<v15LevelJSON>(json)
                             ?? throw new JsonSerializationException("Level JSON deserialized to null");
        return level.level?.zeepHash;
    }

    // Mirrors LevelApi.CreateSource.
    private static LevelSource Source(LevelScriptableObject level)
    {
        level.ForceCheckIfOldOrNewData();
        return new LevelSource(
            level.useLevelV15Data,
            level.UseAvonturenLevel || level.IsAdventureLevel,
            level.UID,
            () => level.GetV15LevelData(),
            () => level.GetOldLevelData());
    }

    // Mirror LevelApi.GetLevelHash / GetLevelHashV2: any exception becomes null.
    private static string AdapterZeepHash(LevelScriptableObject level)
    {
        try
        {
            return Hasher.ZeepHash(Source(level));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static LevelHashV2 AdapterHashV2(LevelScriptableObject level)
    {
        try
        {
            return Hasher.Hash(Source(level)).HashV2;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static LevelScriptableObject Clone(LevelScriptableObject level) =>
        new()
        {
            useLevelV15Data = level.useLevelV15Data,
            UseAvonturenLevel = level.UseAvonturenLevel,
            IsAdventureLevel = level.IsAdventureLevel,
            UID = level.UID,
            V15LevelData = level.V15LevelData,
            OldLevelData = level.OldLevelData
        };

    private static void AssertMatchesOracle(LevelScriptableObject level)
    {
        Assert.Equal(LevelHashingOracle.GetLevelHash(Clone(level)), AdapterZeepHash(Clone(level)));

        LevelHashV2 expected = LevelHashingOracle.GetLevelHashV2(Clone(level));
        LevelHashV2 actual = AdapterHashV2(Clone(level));
        Assert.Equal(expected?.Hash, actual?.Hash);
        Assert.Equal(expected?.ZeepHash, actual?.ZeepHash);
        Assert.Equal(expected == null, actual == null);

        // The hashes LevelApi gets from one Hash call equal the ones it would get from separate calls.
        string zeepHash;
        LevelHashV2 hashV2;
        try
        {
            LevelHashes hashes = Hasher.Hash(Source(Clone(level)));
            zeepHash = hashes.ZeepHash;
            hashV2 = hashes.HashV2;
        }
        catch (Exception)
        {
            zeepHash = LevelHashingOracle.GetLevelHash(Clone(level));
            hashV2 = null;
        }

        Assert.Equal(LevelHashingOracle.GetLevelHash(Clone(level)), zeepHash);
        Assert.Equal(expected?.Hash, hashV2?.Hash);
        Assert.Equal(expected?.ZeepHash, hashV2?.ZeepHash);
    }

    [Theory]
    [MemberData(nameof(CsvVectors), MemberType = typeof(LevelHashingCharacterizationTests))]
    public void CsvFixturesHashToGoldenVectorsInEveryCsvShape(string file)
    {
        Vector vector = Find(file);
        foreach (LevelScriptableObject level in new[]
                 {
                     OldLevel(vector.Lines), V15Level(vector.LfText), V15Level(vector.CrLfText)
                 })
        {
            LevelHashes hashes = Hasher.Hash(Source(level));

            Assert.Equal(vector.ZeepHash, hashes.ZeepHash);
            Assert.Equal(vector.ZeepHash, hashes.HashV2.ZeepHash);
            Assert.Equal(vector.Xxh128, hashes.HashV2.Hash);
            Assert.Equal(vector.ZeepHash, Hasher.ZeepHash(Source(Clone(level))));
            AssertMatchesOracle(level);
        }
    }

    [Theory]
    [MemberData(nameof(JsonVectors), MemberType = typeof(LevelHashingCharacterizationTests))]
    public void JsonFixturesHashToGoldenVectors(string file)
    {
        Vector vector = Find(file);
        LevelScriptableObject level = V15Level(File.ReadAllText(vector.Path));

        LevelHashes hashes = Hasher.Hash(Source(level));

        Assert.Equal(vector.ZeepHash, hashes.ZeepHash);
        Assert.Equal(vector.ZeepHash, hashes.HashV2.ZeepHash);
        Assert.Equal(vector.Xxh128, hashes.HashV2.Hash);
        AssertMatchesOracle(level);
    }

    [Theory]
    [MemberData(nameof(CsvVectors), MemberType = typeof(LevelHashingCharacterizationTests))]
    [MemberData(nameof(JsonVectors), MemberType = typeof(LevelHashingCharacterizationTests))]
    public void AdventureFixturesMatchOracleInEveryBranch(string file)
    {
        Vector vector = Find(file);
        string text = vector.Format == "json" ? File.ReadAllText(vector.Path) : vector.LfText;
        string[] lines = vector.Format == "json" ? new[] { "garbage" } : vector.Lines;

        foreach (bool useV15 in new[] { true, false })
        foreach (bool adventure in new[] { true, false })
        foreach (bool avonturen in new[] { true, false })
        {
            AssertMatchesOracle(new LevelScriptableObject
            {
                useLevelV15Data = useV15, IsAdventureLevel = adventure, UseAvonturenLevel = avonturen,
                UID = Uid, V15LevelData = text, OldLevelData = lines
            });
        }
    }

    public static IEnumerable<object[]> Matrix()
    {
        Vector csv = Find("duplicate-blocks.zeeplevel");
        Vector json = Find("json-exponents.zeeplevel");
        string[] v15Data =
        {
            null, "", "null", "garbage", "{}", "{not json", @"{""level"":null}",
            @"{""level"":{""zeepHash"":""abc""}}", @"{""level"":null,""blox"":[]}", @"{""level"":""x"",""blox"":[]}",
            @"{""level"":{""zeepHash"":5},""blox"":[]}", MinimalJson, MinimalJson.Replace("json-zeep-hash", ""),
            File.ReadAllText(json.Path), csv.LfText, csv.CrLfText, " " + MinimalJson
        };
        string[][] oldData = { null, Array.Empty<string>(), new[] { "garbage" }, csv.Lines };

        for (int v15 = 0; v15 < v15Data.Length; v15++)
        for (int old = 0; old < oldData.Length; old++)
        for (int flags = 0; flags < 8; flags++)
            yield return new object[] { v15, old, flags, v15Data[v15], oldData[old] };
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void EveryFlagAndDataCombinationMatchesOracle(int v15Case, int oldCase, int flags, string v15Data,
        string[] oldData)
    {
        _ = v15Case;
        _ = oldCase;
        AssertMatchesOracle(new LevelScriptableObject
        {
            useLevelV15Data = (flags & 1) != 0,
            IsAdventureLevel = (flags & 2) != 0,
            UseAvonturenLevel = (flags & 4) != 0,
            UID = Uid,
            V15LevelData = v15Data,
            OldLevelData = oldData
        });
    }

    [Fact]
    public void AdventureWithOldDataUsesOldDataForZeepHashAndV15DataForV2()
    {
        Vector csv = Find("small.zeeplevel");
        Vector json = Find("skull-island.zeeplevel");
        LevelScriptableObject level = OldLevel(csv.Lines, adventure: true);
        level.V15LevelData = File.ReadAllText(json.Path);

        LevelHashes hashes = Hasher.Hash(Source(level));

        Assert.Equal(Uid, hashes.ZeepHash);
        Assert.Equal(Uid, hashes.HashV2.ZeepHash);
        Assert.Equal(json.Xxh128, hashes.HashV2.Hash);
    }

    [Fact]
    public void ZeepHashOnlyReadsTheDataItHashes()
    {
        LevelScriptableObject level = OldLevel(Find("small.zeeplevel").Lines, adventure: true);
        level.V15LevelData = MinimalJson;

        Hasher.ZeepHash(Source(level));

        Assert.Equal(0, level.V15Reads);
        Assert.Equal(1, level.OldReads);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void HashReadsEachDataSourceAtMostOnce(bool useV15, bool adventure)
    {
        Vector csv = Find("small.zeeplevel");
        LevelScriptableObject level = new()
        {
            useLevelV15Data = useV15, IsAdventureLevel = adventure, UID = Uid,
            V15LevelData = csv.LfText, OldLevelData = csv.Lines
        };

        LevelHashes hashes = Hasher.Hash(Source(level));

        Assert.NotNull(hashes.HashV2);
        Assert.Equal(useV15 ? 1 : 0, level.V15Reads);
        Assert.Equal(useV15 ? 0 : 1, level.OldReads);
    }

    [Fact]
    public void UnreadableJsonThrowsForTheAdapterToLog()
    {
        Assert.ThrowsAny<JsonException>(() => Hasher.ZeepHash(Source(V15Level("{not json"))));
        Assert.ThrowsAny<JsonException>(() => Hasher.Hash(Source(V15Level("{not json"))));
    }

    [Fact]
    public void JsonWithoutLevelObjectHashesToNullWithoutThrowing()
    {
        Assert.Null(Hasher.ZeepHash(Source(V15Level("{}"))));
        Assert.Null(Hasher.ZeepHash(Source(V15Level(@"{""level"":null}"))));
        Assert.Equal(Uid, Hasher.ZeepHash(Source(V15Level("{}", adventure: true))));
    }

    [Fact]
    public void MissingDataHashesToNullWithoutThrowing()
    {
        Assert.Equal(new LevelHashes(null, null), Hasher.Hash(Source(V15Level(null))));
        Assert.Equal(new LevelHashes(null, null), Hasher.Hash(Source(OldLevel(null))));
        Assert.Equal(new LevelHashes(null, null), Hasher.Hash(Source(OldLevel(Array.Empty<string>()))));
    }
}
