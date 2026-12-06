namespace ZeepSDK.ChatCommands;

internal sealed class ChatCommandRegistration : IChatCommandRegistration
{
    /// <summary>
    /// A registration that never took effect; disposing it does nothing.
    /// </summary>
    public static readonly IChatCommandRegistration Failed = new ChatCommandRegistration(null);

    private readonly IChatCommand command;

    public ChatCommandRegistration(IChatCommand command)
    {
        this.command = command;
        IsRegistered = command != null;
    }

    public bool IsRegistered { get; private set; }

    /// <summary>
    /// Called by the registry when the command is unregistered by any means.
    /// </summary>
    internal void Revoke() => IsRegistered = false;

    public void Dispose()
    {
        if (IsRegistered)
            ChatCommandRegistry.Unregister(command, sameInstanceOnly: true);
    }
}
