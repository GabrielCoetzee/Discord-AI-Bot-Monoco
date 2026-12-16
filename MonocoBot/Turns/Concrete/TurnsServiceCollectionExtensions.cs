using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MonocoBot.Turns;

public static class TurnsServiceCollectionExtensions
{
    public static IServiceCollection AddTurns(this IServiceCollection services)
    {
        services.AddSingleton<IMessageContextAccessor, MessageContextAccessor>();
        services.AddSingleton<IPendingConfirmations, PendingConfirmations>();
        services.TryAddSingleton(TimeProvider.System);

        return services;
    }
}
