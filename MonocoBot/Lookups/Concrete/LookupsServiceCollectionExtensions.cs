namespace MonocoBot.Lookups;

public static class LookupsServiceCollectionExtensions
{
    public static IServiceCollection AddLookups(this IServiceCollection services)
    {
        services.AddSingleton<WebSearchTools>();
        services.AddSingleton<SteamTools>();
        services.AddSingleton<WeatherTools>();

        return services;
    }
}
