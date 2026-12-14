namespace MonocoBot.Turns;

public static class TurnsServiceCollectionExtensions
{
    public static IServiceCollection AddTurns(this IServiceCollection services)
    {
        services.AddSingleton<IMessageContextAccessor, MessageContextAccessor>();

        return services;
    }
}
