using MonocoBot.Configuration;

namespace MonocoBot.Storage;

public static class BlobJsonDocumentStoreFactory
{
    public static BlobJsonDocumentStore<TDocument> Create<TDocument>(BotOptions settings, string blobName)
        where TDocument : class, new()
        => new(settings.StorageConnectionString, settings.StorageContainerName, blobName, maxAttempts: 5);
}
