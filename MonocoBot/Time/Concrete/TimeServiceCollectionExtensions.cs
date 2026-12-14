namespace MonocoBot.Time;

public static class TimeServiceCollectionExtensions
{
    public static IServiceCollection AddTime(this IServiceCollection services)
    {
        services.AddSingleton<IBotTimeZone, BotTimeZone>();
        services.AddSingleton<DateTimeTools>();

        return services;
    }
}
