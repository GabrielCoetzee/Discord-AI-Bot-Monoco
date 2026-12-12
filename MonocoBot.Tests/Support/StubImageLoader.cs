using MonocoBot.Models;
using MonocoBot.Services;

namespace MonocoBot.Tests.Support;

/// <summary>
/// An image loader that returns whatever it was handed, so a test can say exactly which
/// attachments the model got to look at without any HTTP.
/// </summary>
public class StubImageLoader : IAttachmentImageLoader
{
    private readonly Dictionary<ulong, LoadedImage> _loaded;

    public StubImageLoader(params ulong[] attachmentIdsThatLoad)
    {
        _loaded = attachmentIdsThatLoad.ToDictionary(
            id => id,
            _ => new LoadedImage(new byte[] { 1, 2, 3 }, "image/png"));
    }

    public IReadOnlyList<ChannelMessage> Received { get; private set; } = [];

    public Task<IReadOnlyDictionary<ulong, LoadedImage>> LoadAsync(
        IReadOnlyList<ChannelMessage> messages,
        CancellationToken cancellationToken = default)
    {
        Received = messages;

        return Task.FromResult<IReadOnlyDictionary<ulong, LoadedImage>>(_loaded);
    }
}
