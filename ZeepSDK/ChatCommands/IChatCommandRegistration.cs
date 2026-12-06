using System;
using JetBrains.Annotations;

namespace ZeepSDK.ChatCommands;

/// <summary>
/// A chat command registration. Dispose it to unregister the command.
/// </summary>
/// <remarks>
/// Disposing removes the command from every scope it is registered in (both halves of a mixed command)
/// together with all of its aliases. Disposing more than once, or after the command was unregistered another
/// way, does nothing.
/// </remarks>
[PublicAPI]
public interface IChatCommandRegistration : IDisposable
{
    /// <summary>
    /// Whether the command from this registration is still registered. False when registration failed.
    /// </summary>
    bool IsRegistered { get; }
}
