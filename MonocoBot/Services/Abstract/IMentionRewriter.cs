namespace MonocoBot.Services;

/// <summary>
/// Turns a plain "@Duke" the model wrote into a tag that actually notifies Duke.
/// </summary>
/// <remarks>
/// The reply path has no addressee parameter to read, so who was meant is worked out from the
/// members of the channel's guild, and only an unambiguous full name is accepted. Tagging the
/// wrong person is worse than tagging nobody, which is why a shortened name is honoured on an
/// errand — where the addressee is stated outright — and refused here.
/// </remarks>
public interface IMentionRewriter
{
    /// <summary>
    /// Resolved against the guild of the turn being answered.
    /// </summary>
    string Rewrite(string text);

    /// <summary>
    /// Resolved against a named guild, for an errand carried to a channel in another server.
    /// </summary>
    /// <remarks>
    /// The ambient context holds the guild the errand was *asked* in, which is routinely not the
    /// one it is delivered to — a DM has none at all. Resolving a name against the wrong server
    /// tags whoever happens to answer to it there.
    /// </remarks>
    string RewriteIn(ulong guildId, string text);
}
