using Microsoft.Extensions.AI;
using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IUsageReporter
{
    void Report(ChatResponse response, MessageContext context, ReplyTrigger trigger);
}
