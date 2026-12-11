using System.Text.Json;
using System.Text.Json.Serialization;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace MonocoBot.Services;

public class BlobJsonDocumentStore<TDocument> : IJsonDocumentStore<TDocument> where TDocument : class, new()
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly BlobContainerClient _container;
    private readonly BlobClient _blob;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly int _maxAttempts;

    private bool _containerEnsured;

    public BlobJsonDocumentStore(string connectionString, string containerName, string blobName, int maxAttempts)
    {
        _container = new BlobContainerClient(connectionString, containerName);
        _blob = _container.GetBlobClient(blobName);
        _maxAttempts = maxAttempts;
    }

    public async Task<TDocument> ReadAsync(CancellationToken cancellationToken = default)
    {
        var (document, _) = await LoadAsync(cancellationToken);

        return document;
    }

    public async Task MutateAsync(Func<TDocument, bool> mutate, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);

        try
        {
            for (var attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                var (document, etag) = await LoadAsync(cancellationToken);

                if (!mutate(document))
                    return;

                if (await TryWriteAsync(document, etag, cancellationToken))
                    return;
            }

            throw new InvalidOperationException(
                $"Could not write {_blob.Name} after {_maxAttempts} attempts due to concurrent modification.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<(TDocument Document, ETag? ETag)> LoadAsync(CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);

        try
        {
            var response = await _blob.DownloadContentAsync(cancellationToken);
            var document = JsonSerializer.Deserialize<TDocument>(response.Value.Content.ToString(), SerializerOptions);

            return (document ?? new TDocument(), response.Value.Details.ETag);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return (new TDocument(), null);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Blob {_blob.Name} does not contain valid JSON and must be repaired or deleted before it can be used again.", ex);
        }
    }

    private async Task<bool> TryWriteAsync(TDocument document, ETag? etag, CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(document, SerializerOptions);
        var conditions = etag is null
            ? new BlobRequestConditions { IfNoneMatch = ETag.All }
            : new BlobRequestConditions { IfMatch = etag };

        try
        {
            using var stream = new MemoryStream(payload, writable: false);

            await _blob.UploadAsync(stream, new BlobUploadOptions { Conditions = conditions }, cancellationToken);

            return true;
        }
        catch (RequestFailedException ex) when (ex.Status is 409 or 412)
        {
            return false;
        }
    }

    private async Task EnsureContainerAsync(CancellationToken cancellationToken)
    {
        if (_containerEnsured)
            return;

        await _container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        _containerEnsured = true;
    }
}
