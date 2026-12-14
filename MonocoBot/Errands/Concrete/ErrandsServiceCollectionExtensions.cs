using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Storage;

namespace MonocoBot.Errands;

public static class ErrandsServiceCollectionExtensions
{
    public static IServiceCollection AddErrands(this IServiceCollection services)
    {
        services.AddSingleton<IDiscordGateway, DiscordGateway>();
        services.AddSingleton<IOutboundRateLimiter, SlidingWindowRateLimiter>();
        services.AddSingleton<IOutboundMessenger, DiscordOutboundMessenger>();

        // Blob-backed persistence is optional: with no connection string the bot still runs, and the
        // scheduling tool reports that it is unconfigured rather than failing at startup.
        services.AddSingleton<IScheduledMessageStore>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<BotOptions>>().Value;

            if (string.IsNullOrWhiteSpace(settings.StorageConnectionString))
                return new UnconfiguredScheduledMessageStore();

            return new BlobScheduledMessageStore(
                BlobJsonDocumentStoreFactory.Create<ScheduledMessageDocument>(settings, "scheduled-messages.json"));
        });

        services.AddSingleton<MessengerTools>();

        return services;
    }
}
