namespace ZeepSDK.Level;

/// <summary>
/// Both hashes of a level: the legacy zeepHash and the V2 hash (null when the level has no zeepHash).
/// </summary>
internal sealed record LevelHashes(string ZeepHash, LevelHashV2 HashV2);
