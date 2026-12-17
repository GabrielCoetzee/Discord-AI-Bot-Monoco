namespace MonocoBot.Turns;

public interface IMessageContextAccessor
{
    MessageContext? Current { get; set; }

    MessageContext Require();
}
