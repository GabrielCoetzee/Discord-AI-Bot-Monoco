namespace MonocoBot.Replies;

public static class RepliesServiceCollectionExtensions
{
    public static IServiceCollection AddReplies(this IServiceCollection services)
    {
        services.AddSingleton<IMessageSender, DiscordMessageSender>();
        services.AddSingleton<IReplyDelivery, ReplyDelivery>();
        services.AddSingleton<IAddressedCommands, AddressedCommands>();

        return services;
    }
}
