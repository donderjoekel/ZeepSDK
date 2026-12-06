using System;

namespace ZeepSDK.Level;

/// <summary>
/// The level facts <see cref="LevelHasher"/> needs, free of game types.
/// </summary>
/// <param name="UseLevelV15Data">Whether the level stores its blocks in the V15 format (JSON or CSV text).</param>
/// <param name="IsAdventure">Whether the level is an adventure (or Avonturen) level, which hashes to its UID.</param>
/// <param name="Uid">The level's UID.</param>
/// <param name="ReadV15Data">Reads the V15 level text; only called when the hasher needs it.</param>
/// <param name="ReadOldData">Reads the old CSV level lines; only called when the hasher needs them.</param>
internal sealed record LevelSource(
    bool UseLevelV15Data,
    bool IsAdventure,
    string Uid,
    Func<string> ReadV15Data,
    Func<string[]> ReadOldData);
