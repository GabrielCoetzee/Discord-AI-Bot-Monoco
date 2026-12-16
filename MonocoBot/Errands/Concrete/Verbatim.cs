using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MonocoBot.Errands;

/// <summary>
/// Text as it was written rather than as Discord would render it, so nothing in it can hide from whoever is asked to
/// approve it, and two texts that differ never look alike. Markdown is escaped, so a spoiler, a masked link, a mention
/// or a list number shows its source. A space or a line break whose presence or number could not be read off the
/// screen is marked, and any character that would show as nothing, or that is not plain text in the alphabet its part
/// is written in, is shown as its code.
/// </summary>
public static partial class Verbatim
{
    public const string HiddenSpace = "\u2423";
    public const string HiddenBreak = "\u2424";
    public const string LatinAlphabet = "Latin";

    private const string Markdown = "\\*_~`|<>#-:/[]().+";

    /// <remarks>
    /// Common enough in ordinary writing to be shown as themselves, and none passes for a plain character: what
    /// each looks like is escaped, or shaped differently enough to tell apart. The curly quotes are not here, since
    /// each passes for a straight one, and a message has them straightened before it is shown.
    /// </remarks>
    private const string Typography = "\u201E\u00AB\u00BB\u2013\u2014\u2026\u2022\u00B0\u20AC\u00A3";

    private enum Mark
    {
        Unseen,
        Space,
        Break,
        Coded
    }

    private static readonly Dictionary<Mark, string> Explanations = new()
    {
        [Mark.Unseen] = " Characters that would show as nothing are shown as their code, like \u2039U+200B\u203a.",
        [Mark.Space] = $" Spaces that would not show are marked {HiddenSpace}.",
        [Mark.Break] = $" Line breaks that would not show are marked {HiddenBreak}.",
        [Mark.Coded] = " Characters that could be taken for others, such as a letter from another alphabet than the rest, are shown as their code, like \u2039U+0435\u203a."
    };

    /// <remarks>
    /// Discord drops the spaces and line breaks at either end of a message, so one that a split leaves at the edge of
    /// a message is marked as one that would not show.
    /// </remarks>
    private static readonly Dictionary<string, string> AtAnEdge = new()
    {
        [" "] = HiddenSpace,
        ["\n"] = $"{HiddenBreak}\n"
    };

    /// <remarks>
    /// The letters living languages write in Latin, and no others: Latin Extended-B and the IPA letters only where a
    /// language still uses them (Vietnamese, Pinyin, Romanian, Azerbaijani, Sami and Danish forms), since the rest,
    /// such as the clicks, the tone letters, ezh, yogh and ou, pass for "|", "!", "5", "3" and "8". Also left out:
    /// kra, the long s forms, the capital sharp s and the Middle Welsh letters.
    /// </remarks>
    private static readonly Alphabet Latin = new(
        LatinAlphabet,
        [
            (0x41, 0x5A), (0x61, 0x7A), (0xC0, 0xD6), (0xD8, 0xF6), (0xF8, 0x137), (0x139, 0x17F), (0x18F, 0x18F),
            (0x1A0, 0x1A1), (0x1AF, 0x1B0), (0x1CD, 0x1DC), (0x1DE, 0x1F5), (0x1F8, 0x1FF), (0x218, 0x21B),
            (0x259, 0x259), (0x1E00, 0x1E9B), (0x1EA0, 0x1EF9)
        ]);

    /// <remarks>
    /// Where the letters and marks of each alphabet that living languages write lie, and the few punctuation marks
    /// of its own common enough to be shown as themselves. Its digits, symbols and any other punctuation are shown as
    /// codes, since so many pass for ASCII ones: a zero for "o", a Hebrew geresh for "'", a Greek koronis for "'".
    /// Left out are archaic letters, letters that look like another of the same alphabet, such as the Cyrillic
    /// palochka beside "\u0406", scribal and cantillation marks, and the Arabic tatweel, which stretches a word by
    /// as much as it is repeated. A message in an alphabet missing here is shown as codes, which is the price of
    /// never letting a character pass for one it only looks like.
    /// </remarks>
    private static readonly Alphabet[] Alphabets =
    [
        Latin,
        new("Greek", [(0x386, 0x386), (0x388, 0x3CE), (0x1F00, 0x1FFF)]),
        new("Cyrillic", [(0x400, 0x45F), (0x48A, 0x4BF), (0x4C1, 0x4CE), (0x4D0, 0x4FF)]),
        new("Armenian", [(0x531, 0x556), (0x560, 0x588)]),
        new("Hebrew", [(0x5B0, 0x5B9), (0x5BB, 0x5BD), (0x5BF, 0x5BF), (0x5C1, 0x5C2), (0x5D0, 0x5EA)]),
        new("Arabic", [(0x620, 0x63F), (0x641, 0x655), (0x670, 0x6D3)], "\u060C\u061B\u061F"),
        new("Devanagari", [(0x900, 0x950), (0x955, 0x963), (0x972, 0x97F)], "\u0964\u0965"),
        new("Bengali", [(0x980, 0x9E3), (0x9F0, 0x9F1)]),
        new("Gurmukhi", [(0xA00, 0xA65), (0xA70, 0xA7F)]),
        new("Gujarati", [(0xA80, 0xAE3), (0xAF9, 0xAFF)]),
        new("Oriya", [(0xB00, 0xB65), (0xB71, 0xB71)]),
        new("Tamil", [(0xB80, 0xBE5)]),
        new("Telugu", [(0xC00, 0xC65)]),
        new("Kannada", [(0xC80, 0xCE5), (0xCF1, 0xCFF)]),
        new("Malayalam", [(0xD00, 0xD65), (0xD7A, 0xD7F)]),
        new("Sinhala", [(0xD80, 0xDE5), (0xDF2, 0xDF3)]),
        new("Thai", [(0xE01, 0xE4E)]),
        new("Lao", [(0xE81, 0xECF), (0xEDC, 0xEDF)]),
        new("Tibetan", [(0xF00, 0xF00), (0xF40, 0xFBC)]),
        new("Myanmar", [(0x1000, 0x103F), (0x1050, 0x108F)]),
        new("Georgian", [(0x10A0, 0x10FA), (0x10FC, 0x10FF), (0x1C90, 0x1CBF)]),
        new("Hangul", [(0xAC00, 0xD7A3)]),
        new("Ethiopic", [(0x1200, 0x135F)]),
        new("Khmer", [(0x1780, 0x17D3)]),
        new("Chinese and Japanese", [(0x3005, 0x3006), (0x3031, 0x3035), (0x303B, 0x303C), (0x3041, 0x3096), (0x3099, 0x309F), (0x30A1, 0x30FA), (0x30FC, 0x30FF), (0x3400, 0x4DBF), (0x4E00, 0x9FFF), (0x20000, 0x323AF)], "\u3001\u3002\u300C\u300D\u300E\u300F")
    ];

    public static string Show(Passage passage) => string.Concat(Pieces(passage));

    /// <summary>
    /// The text split into messages, between characters and never inside an escape or a mark, so no message can begin
    /// with formatting that its backslash was left behind in the one before.
    /// </summary>
    public static IReadOnlyList<string> Chunks(Passage passage, int maxLength = Constants.DiscordMaxMessageLength)
    {
        var chunks = new List<List<string>>();
        var chunk = new List<string>();
        var length = 0;

        foreach (var piece in Pieces(passage))
        {
            if (chunk.Count > 0 && length + piece.Length + Growth(chunk[0]) + Growth(piece) > maxLength)
            {
                chunks.Add(chunk);
                chunk = [];
                length = 0;
            }

            chunk.Add(piece);
            length += piece.Length;
        }

        if (chunk.Count > 0)
            chunks.Add(chunk);

        return [.. chunks.Select(MarkEdges)];
    }

    /// <summary>
    /// What the marks in the shown text stand for, naming only the kinds it has.
    /// </summary>
    public static string Legend(params IEnumerable<string> shown)
        => string.Concat(shown
            .SelectMany(MarksIn)
            .Distinct()
            .Order()
            .Select(mark => Explanations[mark]));

    private static IEnumerable<Mark> MarksIn(string shown)
    {
        if (shown.Contains(HiddenSpace))
            yield return Mark.Space;

        if (shown.Contains(HiddenBreak))
            yield return Mark.Break;

        foreach (Match code in Codes().Matches(shown))
            yield return IsUnseen(new Rune(Convert.ToInt32(code.Groups[1].Value, 16))) ? Mark.Unseen : Mark.Coded;
    }

    private static string MarkEdges(List<string> chunk)
    {
        chunk[0] = AtAnEdge.GetValueOrDefault(chunk[0], chunk[0]);
        chunk[^1] = AtAnEdge.GetValueOrDefault(chunk[^1], chunk[^1]);

        return string.Concat(chunk);
    }

    private static int Growth(string piece)
        => AtAnEdge.TryGetValue(piece, out var marked) ? marked.Length - piece.Length : 0;

    private static List<string> Pieces(Passage passage)
    {
        var parts = passage.Parts.Select(part => part.EnumerateRunes().ToArray()).ToList();
        var runes = parts.SelectMany(part => part).ToArray();
        var alphabets = parts.SelectMany(part => Enumerable.Repeat(UsualAlphabet(part), part.Length)).ToArray();

        return [.. runes.Select((_, index) => Piece(runes, index, alphabets[index]))];
    }

    private static string Piece(Rune[] runes, int index, Alphabet? usual)
    {
        var rune = runes[index];

        if (rune.Value == ' ')
            return IsHiddenSpace(runes, index) ? HiddenSpace : " ";

        if (rune.Value == '\n')
            return Break(runes, index);

        if (IsUnseen(rune) || !IsPlain(runes, index, usual))
            return $"\u2039U+{rune.Value:X4}\u203a";

        return rune.IsAscii && Markdown.Contains((char)rune.Value)
            ? $"\\{(char)rune.Value}"
            : rune.ToString();
    }

    /// <remarks>
    /// One space between two things that show is seen. Any other is not: one at the start or end of a line, or one
    /// beside another space, whose number nobody can read off the screen.
    /// </remarks>
    private static bool IsHiddenSpace(Rune[] runes, int index)
        => index == 0
        || index == runes.Length - 1
        || runes[index - 1].Value is ' ' or '\n'
        || runes[index + 1].Value == '\n';

    /// <remarks>
    /// A line break between two lines that show is seen. Any other is not: one at the start or end of the text, or one
    /// after another, since how many empty lines stand together cannot be read off the screen either. The mark goes
    /// on the empty line, so each shows as one.
    /// </remarks>
    private static string Break(Rune[] runes, int index)
    {
        var endsAnEmptyLine = index == 0 || runes[index - 1].Value == '\n';
        var endsTheText = index == runes.Length - 1;

        return $"{(endsAnEmptyLine ? HiddenBreak : "")}\n{(endsTheText ? HiddenBreak : "")}";
    }

    /// <remarks>
    /// Anything that renders as nothing, or as a space indistinguishable from an ordinary one, can carry what the
    /// model was told without anyone seeing it: zero-width and other format characters, Unicode tags, variation
    /// selectors, fillers that draw blank, and code points a font may draw as nothing at all.
    /// </remarks>
    private static bool IsUnseen(Rune rune)
        => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.Control
                or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
            || rune.Value is (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF) or (>= 0x180B and <= 0x180F)
                or 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0 or 0x16FE4 or 0x1D159;

    /// <remarks>
    /// Plain is what cannot be taken for anything else: printable ASCII, though its letters only where the part is
    /// written in the Latin alphabet; the letters and marks of the alphabet the part is written in, and its few
    /// punctuation marks of its own; a little common typography; and emoji. Anything else is shown as its code: a
    /// letter from another alphabet, which can look like one of this one's, a sign or a digit that can look like an
    /// ASCII one, a symbol drawn as text, and a compatibility form, such as the Kelvin sign, a fullwidth letter or a
    /// spacing accent, which looks like what it folds into. So is a mark written twice over, which can draw as once.
    /// What remains are lookalikes within one alphabet, such as "\u00D0" and "\u0110", or katakana "\u30ED" and the
    /// character "\u53E3".
    /// </remarks>
    private static bool IsPlain(Rune[] runes, int index, Alphabet? usual)
    {
        var rune = runes[index];

        if (rune.IsAscii)
            return !Rune.IsLetter(rune) || usual == Latin;

        if (IsTypography(rune))
            return true;

        if (Folds(rune))
            return false;

        return IsEmoji(rune) || (usual is not null && usual.Writes(rune) && !RepeatsTheMarkBefore(runes, index));
    }

    private static bool IsTypography(Rune rune) => rune.IsBmp && Typography.Contains((char)rune.Value);

    private static bool IsEmoji(Rune rune) => Emoji.Any(range => rune.Value >= range.First && rune.Value <= range.Last);

    private static bool Folds(Rune rune)
    {
        var written = rune.ToString();

        return written.Normalize(NormalizationForm.FormKC) != written;
    }

    private static bool RepeatsTheMarkBefore(Rune[] runes, int index)
        => index > 0 && runes[index - 1] == runes[index] && IsMark(runes[index]);

    private static bool IsMark(Rune rune)
        => Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;

    /// <summary>
    /// The alphabet most of a part's letters are written in, the first of them to appear if two are tied.
    /// </summary>
    private static Alphabet? UsualAlphabet(IEnumerable<Rune> runes)
        => runes
            .Where(Rune.IsLetter)
            .Select(rune => Alphabets.FirstOrDefault(alphabet => alphabet.Has(rune)))
            .OfType<Alphabet>()
            .GroupBy(alphabet => alphabet)
            .MaxBy(letters => letters.Count())
            ?.Key;

    [GeneratedRegex("\u2039U\\+([0-9A-F]{4,6})\u203A")]
    private static partial Regex Codes();

    /// <summary>
    /// The name of the alphabet most of a text's letters are written in, or null if none of them is in one this knows.
    /// </summary>
    public static string? AlphabetOf(string text) => UsualAlphabet(text.EnumerateRunes())?.Name;

    private sealed record Alphabet(string Name, (int First, int Last)[] Ranges, string Punctuation = "")
    {
        public bool Has(Rune rune) => Ranges.Any(range => rune.Value >= range.First && rune.Value <= range.Last);

        public bool Writes(Rune rune)
            => (Has(rune) && (Rune.IsLetter(rune) || IsMark(rune)))
            || (rune.IsBmp && Punctuation.Contains((char)rune.Value));
    }
}
