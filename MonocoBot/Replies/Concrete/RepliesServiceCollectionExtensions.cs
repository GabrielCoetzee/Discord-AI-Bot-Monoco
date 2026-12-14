namespace MonocoBot.Replies;

public static class RepliesServiceCollectionExtensions
{
    public static IServiceCollection AddReplies(this IServiceCollection services)
    {
        services.AddSingleton<IMessageContextAccessor, MessageContextAccessor>();
        services.AddSingleton<IMessageSender, DiscordMessageSender>();

        return services;
    }
}
