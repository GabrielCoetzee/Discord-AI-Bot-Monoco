namespace MonocoBot.Turns;

/// <summary>
/// The context lives in a static <see cref="AsyncLocal{T}"/>, as in ASP.NET Core's <c>HttpContextAccessor</c>:
/// <c>DiscordBotService</c> sets it through its own instance and every tool reads it through theirs, so an
/// instance field would be correct only for as long as the accessor stayed a singleton.
/// </summary>
public class MessageContextAccessor : IMessageContextAccessor
{
    private static readonly AsyncLocal<MessageContext?> CurrentContext = new();

    public MessageContext? Current
    {
        get => CurrentContext.Value;
        set => CurrentContext.Value = value;
    }

    public MessageContext Require()
        => Current ?? throw new InvalidOperationException("No message context is active for the current call.");
}
