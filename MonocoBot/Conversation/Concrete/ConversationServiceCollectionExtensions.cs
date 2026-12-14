using Microsoft.Extensions.Options;
using MonocoBot.Configuration;

namespace MonocoBot.Conversation;

public static class ConversationServiceCollectionExtensions
{
    public static IServiceCollection AddConversation(this IServiceCollection services)
    {
        services.AddSingleton<ISystemPromptProvider>(sp =>
            new SystemPromptProvider(sp.GetRequiredService<IOptions<BotOptions>>().Value.Name));

        services.AddSingleton<IMessageContentProcessor, MessageContentProcessor>();
        services.AddSingleton<IChannelHistoryProvider, DiscordChannelHistoryProvider>();
        services.AddSingleton<IAttachmentImageLoader, AttachmentImageLoader>();
        services.AddSingleton<IConversationBuilder, ConversationBuilder>();
        services.AddSingleton<ConversationTools>();

        return services;
    }
}
