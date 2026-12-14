using MonocoBot.Turns;

namespace MonocoBot.Tests.Turns;

/// <summary>
/// Registered as anything but a singleton, an accessor holding the context per instance would leave
/// every tool reading nothing: each would see its own empty slot, not the one the bot service filled.
/// </summary>
public class MessageContextAccessorTests
{
    [Fact]
    public void AContextSetThroughOneAccessorIsReadThroughAnother()
    {
        var setter = new MessageContextAccessor();
        var reader = new MessageContextAccessor();
        var context = new MessageContext(1, "Requester", 2, 3);

        setter.Current = context;

        try
        {
            Assert.Same(context, reader.Current);
        }
        finally
        {
            setter.Current = null;
        }
    }
}
