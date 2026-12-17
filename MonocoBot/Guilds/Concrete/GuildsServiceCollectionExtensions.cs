namespace MonocoBot.Guilds;

public static class GuildsServiceCollectionExtensions
{
    public static IServiceCollection AddGuilds(this IServiceCollection services)
    {
        services.AddSingleton<IGuildDirectory, DiscordGuildDirectory>();
        services.AddSingleton<IUserResolver, DiscordUserResolver>();
        services.AddSingleton<IChannelResolver, DiscordChannelResolver>();
        services.AddSingleton<DirectoryTools>();

        return services;
    }
}
