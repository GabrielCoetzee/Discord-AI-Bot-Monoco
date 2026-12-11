using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IMessageContextAccessor
{
    MessageContext? Current { get; set; }

    MessageContext Require();
}
