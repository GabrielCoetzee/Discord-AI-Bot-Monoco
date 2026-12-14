using Microsoft.Extensions.AI;
using MonocoBot.Replies;

namespace MonocoBot.Ai;

public interface IUsageReporter
{
    void Report(ChatResponse response, MessageContext context, ReplyTrigger trigger);
}
