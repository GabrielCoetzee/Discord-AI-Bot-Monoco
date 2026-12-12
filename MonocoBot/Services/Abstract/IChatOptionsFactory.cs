using Microsoft.Extensions.AI;

namespace MonocoBot.Services;

public interface IChatOptionsFactory
{
    ChatOptions Create();

    ChatOptions CreateAmbient();
}
