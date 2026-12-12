using MonocoBot.Models;

namespace MonocoBot.Services;

public interface IAttachmentImageLoader
{
    /// <summary>
    /// Fetches the images from a window of channel messages that the model can actually be shown,
    /// keyed by attachment id. An attachment missing from the result is one the model cannot see.
    /// </summary>
    Task<IReadOnlyDictionary<ulong, LoadedImage>> LoadAsync(
        IReadOnlyList<ChannelMessage> messages,
        CancellationToken cancellationToken = default);
}
