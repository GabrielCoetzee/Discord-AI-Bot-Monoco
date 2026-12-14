namespace MonocoBot.Replies;

public interface IMessageContextAccessor
{
    MessageContext? Current { get; set; }

    MessageContext Require();
}
