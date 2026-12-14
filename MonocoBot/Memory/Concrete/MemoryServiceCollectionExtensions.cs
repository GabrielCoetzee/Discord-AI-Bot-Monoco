using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Storage;

namespace MonocoBot.Memory;

public static class MemoryServiceCollectionExtensions
{
    public static IServiceCollection AddMemory(this IServiceCollection services)
    {
        // Blob-backed persistence is optional: with no connection string the bot still runs, and the
        // memory tools report that they are unconfigured rather than failing at startup.
        services.AddSingleton<IMemoryStore>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<BotOptions>>().Value;

            if (string.IsNullOrWhiteSpace(settings.StorageConnectionString))
                return new UnconfiguredMemoryStore();

            return new BlobMemoryStore(
                BlobJsonDocumentStoreFactory.Create<MemoryDocument>(settings, "memories.json"),
                settings.MaxMemoriesPerSubject);
        });

        services.AddSingleton<MemoryTools>();

        return services;
    }
}
