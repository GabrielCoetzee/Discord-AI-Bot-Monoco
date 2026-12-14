using Microsoft.Extensions.AI;

namespace MonocoBot.Ai;

public interface IChatOptionsFactory
{
    ChatOptions Create();

    ChatOptions CreateAmbient();
}
