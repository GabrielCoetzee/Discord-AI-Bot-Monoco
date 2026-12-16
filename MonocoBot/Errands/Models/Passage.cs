namespace MonocoBot.Errands;

/// <summary>
/// Text written in parts by different hands, such as a message and the name signed beneath it, or the bot's own words
/// around the name of a channel. <see cref="Verbatim"/> reads each part by its own alphabet, so a name in one does not
/// make a message in another look out of place.
/// </summary>
public sealed class Passage
{
    public Passage(params IReadOnlyList<string> parts)
    {
        Parts = parts;
    }

    public IReadOnlyList<string> Parts { get; }

    public string Text => string.Concat(Parts);

    public override string ToString() => Text;

    public static implicit operator Passage(string text) => new(text);
}
