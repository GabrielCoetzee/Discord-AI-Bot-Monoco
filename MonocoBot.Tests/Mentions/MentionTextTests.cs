using MonocoBot.Mentions;
using Xunit;

namespace MonocoBot.Tests.Mentions;

public class MentionTextTests
{
    /// <summary>
    /// A caller that claims a zero-length name does not stop the scan dead.
    /// </summary>
    /// <remarks>
    /// Neither caller returns one today, but <see cref="MentionText.Promote"/> is a public contract
    /// and an infinite loop is not a reasonable way to discover a third one got it wrong. The scan
    /// runs on every outbound message, so it would hang the send path, not merely fail it.
    /// </remarks>
    [Fact]
    public void AZeroLengthMatchDoesNotStallTheScan()
        => Assert.Equal("hey @Duke there", MentionText.Promote("hey @Duke there", (_, _) => (0, 3003)));

    [Fact]
    public void AMatchIsReplacedWhereverTheWordBegins()
        => Assert.Equal("hey <@3003> there", MentionText.Promote("hey @Duke there", (rest, tagged) => tagged ? (4, 3003UL) : null));
}
