using Flurl.Http.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MonocoBot.Configuration;
using MonocoBot.Models;
using MonocoBot.Services;

namespace MonocoBot.Tests.Services;

/// <summary>
/// The model is shown a picture only when the bytes are genuinely in hand. Everything else — a
/// file that is not an image, one past the cap, one too large, one whose fetch failed — must be
/// absent from the result, because the conversation builder reads absence as "cannot see it" and
/// says so in the transcript.
/// </summary>
public class AttachmentImageLoaderTests : IDisposable
{
    private readonly HttpTest _httpTest = new();

    public void Dispose()
    {
        _httpTest.Dispose();

        GC.SuppressFinalize(this);
    }

    private static AttachmentImageLoader Loader(int maxImages = 4, int maxMegabytes = 8)
        => new(
            Options.Create(new BotOptions { MaxImagesPerRequest = maxImages, MaxImageMegabytes = maxMegabytes }),
            NullLogger<AttachmentImageLoader>.Instance);

    private static ChannelMessage Message(ulong id, ChannelAttachment[] attachments, bool isSelf = false)
        => new(id, 1, "Venom", isSelf, "look", DateTimeOffset.UtcNow, [], attachments);

    private static ChannelAttachment Image(
        ulong id,
        string filename = "meme.png",
        string? contentType = "image/png",
        int size = 1000)
        => new(id, filename, contentType, $"https://cdn.discordapp.com/attachments/{id}/{filename}", size);

    [Fact]
    public async Task FetchesAnImageAttachment()
    {
        _httpTest.RespondWith("bytes");

        var loaded = await Loader().LoadAsync([Message(1, [Image(10)])]);

        Assert.True(loaded.ContainsKey(10));
        Assert.Equal("image/png", loaded[10].MediaType);
    }

    [Fact]
    public async Task SkipsAFileThatIsNotAnImage()
    {
        var loaded = await Loader().LoadAsync([Message(1, [Image(10, "notes.pdf", "application/pdf")])]);

        Assert.Empty(loaded);
        Assert.Empty(_httpTest.CallLog);
    }

    /// <summary>
    /// Discord does not always report a content type, and refusing on its absence would make
    /// every such image invisible.
    /// </summary>
    [Fact]
    public async Task FallsBackToTheExtensionWhenNoContentTypeIsReported()
    {
        _httpTest.RespondWith("bytes");

        var loaded = await Loader().LoadAsync([Message(1, [Image(10, "cat.JPEG", contentType: null)])]);

        Assert.Equal("image/jpeg", loaded[10].MediaType);
    }

    /// <summary>
    /// An image type the provider does not read is refused here rather than passed through. Sent
    /// on, it comes back as a 400 mid-reply and costs the user their answer.
    /// </summary>
    [Fact]
    public async Task SkipsAnImageTypeTheProviderDoesNotRead()
    {
        var loaded = await Loader().LoadAsync([Message(1, [Image(10, "old.bmp", "image/bmp")])]);

        Assert.Empty(loaded);
        Assert.Empty(_httpTest.CallLog);
    }

    [Fact]
    public async Task SkipsAnImageLargerThanTheCapWithoutFetchingIt()
    {
        var loaded = await Loader(maxMegabytes: 1).LoadAsync(
            [Message(1, [Image(10, size: 2 * 1024 * 1024)])]);

        Assert.Empty(loaded);
        Assert.Empty(_httpTest.CallLog);
    }

    /// <summary>
    /// The image someone just posted is the one they are talking about, so the cap keeps the
    /// newest rather than whatever the window happened to open with.
    /// </summary>
    [Fact]
    public async Task KeepsTheNewestWhenMoreImagesThanTheCapArePresent()
    {
        _httpTest.RespondWith("bytes");
        _httpTest.RespondWith("bytes");
        _httpTest.RespondWith("bytes");

        var loaded = await Loader(maxImages: 2).LoadAsync(
        [
            Message(1, [Image(10)]),
            Message(2, [Image(20)]),
            Message(3, [Image(30)])
        ]);

        Assert.Equal(2, loaded.Count);
        Assert.True(loaded.ContainsKey(30));
        Assert.True(loaded.ContainsKey(20));
        Assert.False(loaded.ContainsKey(10));
    }

    [Fact]
    public async Task ACapOfZeroFetchesNothing()
    {
        var loaded = await Loader(maxImages: 0).LoadAsync([Message(1, [Image(10)])]);

        Assert.Empty(loaded);
        Assert.Empty(_httpTest.CallLog);
    }

    /// <summary>
    /// Fetching the bytes here rather than handing the provider a URL exists for this case: a
    /// failure has to degrade to an unseen attachment, not to a lost reply.
    /// </summary>
    [Fact]
    public async Task AFailedFetchLeavesTheAttachmentUnseenRatherThanThrowing()
    {
        _httpTest.RespondWith("gone", status: 404);

        var loaded = await Loader().LoadAsync([Message(1, [Image(10)])]);

        Assert.Empty(loaded);
    }

    [Fact]
    public async Task OneFailedFetchDoesNotCostTheOthers()
    {
        _httpTest.RespondWith("gone", status: 404);
        _httpTest.RespondWith("bytes");

        var loaded = await Loader().LoadAsync(
        [
            Message(1, [Image(10)]),
            Message(2, [Image(20)])
        ]);

        Assert.Single(loaded);
    }

    /// <summary>
    /// The bot's own turns are replayed in the assistant role, which carries text only, so an
    /// image found there could never be attached to the message it belongs to.
    /// </summary>
    [Fact]
    public async Task IgnoresAttachmentsOnTheBotsOwnMessages()
    {
        var loaded = await Loader().LoadAsync([Message(1, [Image(10)], isSelf: true)]);

        Assert.Empty(loaded);
        Assert.Empty(_httpTest.CallLog);
    }
}
