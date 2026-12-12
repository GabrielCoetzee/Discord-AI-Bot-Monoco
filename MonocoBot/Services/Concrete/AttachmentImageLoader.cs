using Flurl.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Models;

namespace MonocoBot.Services;

/// <summary>
/// Downloads the image attachments in a window of channel messages so they can be put in front of
/// the model as pictures rather than filenames.
/// </summary>
/// <remarks>
/// The bytes are fetched here rather than handing the provider Discord's CDN URL, for three
/// reasons: a fetch that fails degrades to "you cannot see this" instead of the provider
/// answering 400 and costing the user their reply; a local provider need not reach the public
/// internet; and nothing depends on how long Discord's signed URLs stay valid.
/// <para>
/// Newest first, because the image someone is actually talking about is the one they just posted.
/// An image costs roughly as much as the whole text prompt, so the count is capped rather than
/// letting a channel full of memes decide the bill.
/// </para>
/// </remarks>
public class AttachmentImageLoader : IAttachmentImageLoader
{
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(10);

    private static readonly Dictionary<string, string> MediaTypeByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp"
    };

    private static readonly HashSet<string> SupportedMediaTypes =
        new(MediaTypeByExtension.Values, StringComparer.OrdinalIgnoreCase);

    private readonly ILogger<AttachmentImageLoader> _logger;
    private readonly int _maxImages;
    private readonly long _maxBytes;

    public AttachmentImageLoader(IOptions<BotOptions> options, ILogger<AttachmentImageLoader> logger)
    {
        var settings = options.Value;

        _logger = logger;
        _maxImages = settings.MaxImagesPerRequest;
        _maxBytes = (long)settings.MaxImageMegabytes * 1024 * 1024;
    }

    public async Task<IReadOnlyDictionary<ulong, LoadedImage>> LoadAsync(
        IReadOnlyList<ChannelMessage> messages,
        CancellationToken cancellationToken = default)
    {
        if (_maxImages <= 0)
            return new Dictionary<ulong, LoadedImage>();

        var candidates = Eligible(messages);

        if (candidates.Count == 0)
            return new Dictionary<ulong, LoadedImage>();

        var fetched = await Task.WhenAll(candidates.Select(c => FetchAsync(c.Attachment, c.MediaType, cancellationToken)));

        return fetched
            .Where(result => result is not null)
            .ToDictionary(result => result!.Value.Id, result => result!.Value.Image);
    }

    /// <summary>
    /// The attachments worth spending a request on, newest first.
    /// </summary>
    /// <remarks>
    /// The bot's own turns are skipped: it posts no files, and the assistant role carries text
    /// only, so anything found there could not be attached to the message it belongs to anyway.
    /// </remarks>
    private List<(ChannelAttachment Attachment, string MediaType)> Eligible(IReadOnlyList<ChannelMessage> messages)
        => [.. messages
            .Where(m => !m.IsSelf)
            .SelectMany(m => m.Attachments)
            .Reverse()
            .Select(a => (Attachment: a, MediaType: ImageMediaTypeOf(a)))
            .Where(x => x.MediaType is not null && x.Attachment.SizeBytes <= _maxBytes)
            .Take(_maxImages)
            .Select(x => (x.Attachment, MediaType: x.MediaType!))];

    private async Task<(ulong Id, LoadedImage Image)?> FetchAsync(
        ChannelAttachment attachment,
        string mediaType,
        CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await attachment.Url
                .WithTimeout(FetchTimeout)
                .GetBytesAsync(cancellationToken: cancellationToken);

            // Discord's reported size is authoritative, but the cap is about what gets sent to
            // the provider, so it is the bytes in hand that have to satisfy it.
            if (bytes.LongLength > _maxBytes)
            {
                _logger.LogDebug(
                    "Attachment {Filename} arrived larger than its declared size and was left unseen.",
                    attachment.Filename);

                return null;
            }

            return (attachment.Id, new LoadedImage(bytes, mediaType));
        }
        catch (Exception ex)
        {
            // Never fatal. The attachment simply goes unmentioned as something the model saw, and
            // the conversation builder marks it as one it cannot see.
            _logger.LogWarning(ex, "Could not fetch attachment {Filename}; it will be marked unseen.", attachment.Filename);

            return null;
        }
    }

    /// <summary>
    /// The media type to send this attachment as, or null if it is not an image the model reads.
    /// </summary>
    /// <remarks>
    /// Discord's own content type is trusted first and the extension is only a fallback, because
    /// a file named .jpg is not necessarily one. Either way the answer is normalised to a type
    /// the provider accepts rather than passed through, so an unexpected "image/bmp" is refused
    /// here instead of by the provider mid-reply.
    /// </remarks>
    private static string? ImageMediaTypeOf(ChannelAttachment attachment)
    {
        var declared = attachment.ContentType?.Split(';')[0].Trim();

        if (declared is not null && SupportedMediaTypes.Contains(declared))
            return declared.ToLowerInvariant();

        var extension = Path.GetExtension(attachment.Filename);

        return MediaTypeByExtension.GetValueOrDefault(extension);
    }
}
