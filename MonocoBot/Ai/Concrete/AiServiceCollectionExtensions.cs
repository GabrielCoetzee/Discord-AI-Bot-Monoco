using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;

namespace MonocoBot.Ai;

public static class AiServiceCollectionExtensions
{
    public static IServiceCollection AddAi(this IServiceCollection services)
    {
        services.AddSingleton<IChatClient>(sp =>
            ChatClientFactory.Create(sp.GetRequiredService<IOptions<BotOptions>>().Value));

        services.AddSingleton<IAiToolRegistry, AiToolRegistry>();
        services.AddSingleton<IChatOptionsFactory, ChatOptionsFactory>();
        services.AddSingleton<IUsageReporter, ChatUsageReporter>();

        return services;
    }
}
