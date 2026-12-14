using Microsoft.Extensions.AI;
using MonocoBot.Turns;

namespace MonocoBot.Ai;

public interface IUsageReporter
{
    void Report(ChatResponse response, MessageContext context, ReplyTrigger trigger);
}
