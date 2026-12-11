using MonocoBot.Models;

namespace MonocoBot.Services;

public class MessageContextAccessor : IMessageContextAccessor
{
    private readonly AsyncLocal<MessageContext?> _current = new();

    public MessageContext? Current
    {
        get => _current.Value;
        set => _current.Value = value;
    }

    public MessageContext Require()
        => Current ?? throw new InvalidOperationException("No message context is active for the current call.");
}
