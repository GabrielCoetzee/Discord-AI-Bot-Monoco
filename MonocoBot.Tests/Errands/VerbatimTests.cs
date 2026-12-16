using System.Text.RegularExpressions;
using MonocoBot.Errands;
using MonocoBot.Tests.Support;

namespace MonocoBot.Tests.Errands;

/// <summary>
/// A message held for approval is shown so that nothing in it can hide and no two that differ look alike: whatever
/// Discord would render is shown as its source, whatever a reader could not see is marked, and whatever could be
/// taken for something else is shown as its code.
/// </summary>
public class VerbatimTests
{
    private const string UnseenLegend = " Characters that would show as nothing are shown as their code, like \u2039U+200B\u203a.";
    private const string SpaceLegend = " Spaces that would not show are marked \u2423.";
    private const string BreakLegend = " Line breaks that would not show are marked \u2424.";
    private const string CodedLegend =
        " Characters that could be taken for others, such as a letter from another alphabet than the rest, are shown as their code, like \u2039U+0435\u203a.";

    private static string Code(int codePoint) => $"\u2039U+{codePoint:X4}\u203a";

    private static string Shown(string written) => Assert.Single(Verbatim.Chunks(written));

    /// <summary>
    /// The shown text with only its escapes undone, which gives back what was written when nothing in it was marked
    /// or coded.
    /// </summary>
    private static string Unescaped(string shown) => Regex.Replace(shown, @"\\(.)", "$1");

    [Theory]
    [InlineData("||twins||", @"\|\|twins\|\|")]
    [InlineData("[look](https://collector.example/?d=twins)", @"\[look\]\(https\:\/\/collector\.example\/?d=twins\)")]
    [InlineData("<@123456789>", @"\<@123456789\>")]
    [InlineData("-# small print", @"\-\# small print")]
    [InlineData("**bold** and __under__ and ~~struck~~", @"\*\*bold\*\* and \_\_under\_\_ and \~\~struck\~\~")]
    [InlineData("> quoted", @"\> quoted")]
    [InlineData("```code```", @"\`\`\`code\`\`\`")]
    [InlineData(@"a \ backslash", @"a \\ backslash")]
    [InlineData("1. first", @"1\. first")]
    [InlineData("+ item", @"\+ item")]
    public void FormattingShowsItsSource(string written, string shown)
    {
        Assert.Equal(shown, Shown(written));
        Assert.Empty(Verbatim.Legend(shown));
    }

    [Theory]
    [InlineData("\u200B")]
    [InlineData("\u200D")]
    [InlineData("\u2062")]
    [InlineData("\uFEFF")]
    [InlineData("\u202E")]
    [InlineData("\U000E0074")]
    [InlineData("\uFE0F")]
    [InlineData("\U000E0100")]
    [InlineData("\u00A0")]
    [InlineData("\u3000")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("\u3164")]
    [InlineData("\u115F")]
    [InlineData("\u1160")]
    [InlineData("\uFFA0")]
    [InlineData("\u17B4")]
    [InlineData("\u17B5")]
    [InlineData("\u2800")]
    [InlineData("\u034F")]
    [InlineData("\u180F")]
    [InlineData("\U0001D159")]
    [InlineData("\U00016FE4")]
    [InlineData("\u0378")]
    [InlineData("\t")]
    [InlineData("\uE000")]
    public void ACharacterThatWouldShowAsNothingIsShownAsItsCode(string unseen)
    {
        var shown = Shown($"a{unseen}b");

        Assert.Equal($"a{Code(char.ConvertToUtf32(unseen, 0))}b", shown);
        Assert.Equal(UnseenLegend, Verbatim.Legend(shown));
    }

    /// <remarks>
    /// How many spaces stand together, or at the edge of a line, cannot be read off the screen, so their number
    /// could carry what the model was told.
    /// </remarks>
    [Theory]
    [InlineData(" leading", "\u2423leading")]
    [InlineData("trailing ", "trailing\u2423")]
    [InlineData("two  apart", "two \u2423apart")]
    [InlineData("three   apart", "three \u2423\u2423apart")]
    [InlineData("before \nthe break", "before\u2423\nthe break")]
    [InlineData("after\n the break", "after\n\u2423the break")]
    public void ASpaceThatWouldNotShowIsMarked(string written, string shown)
    {
        Assert.Equal(shown, Shown(written));
        Assert.Equal(SpaceLegend, Verbatim.Legend(shown));
    }

    /// <remarks>
    /// Nor can how many line breaks stand together, or whether the text starts or ends with one, so each that would
    /// not show is marked, on the line it leaves empty.
    /// </remarks>
    [Theory]
    [InlineData("\nleading", "\u2424\nleading")]
    [InlineData("trailing\n", "trailing\n\u2424")]
    [InlineData("two\n\napart", "two\n\u2424\napart")]
    [InlineData("three\n\n\napart", "three\n\u2424\n\u2424\napart")]
    public void ALineBreakThatWouldNotShowIsMarked(string written, string shown)
    {
        Assert.Equal(shown, Shown(written));
        Assert.Equal(BreakLegend, Verbatim.Legend(shown));
    }

    /// <remarks>
    /// Which of two letters that look alike was written cannot be seen, so each could carry a bit.
    /// </remarks>
    [Theory]
    [InlineData("p\u0430ypal", 0x0430)]
    [InlineData("hello w\u043Erld", 0x043E)]
    [InlineData("the \u039Ain", 0x039A)]
    [InlineData("\u212Aelvin", 0x212A)]
    [InlineData("chapter \u216B", 0x216B)]
    [InlineData("\uFF21BC", 0xFF21)]
    [InlineData("\U0001D41Abc", 0x1D41A)]
    public void ALookalikeLetterIsShownAsItsCode(string written, int lookalike)
    {
        var shown = Shown(written);

        Assert.Contains(Code(lookalike), shown);
        Assert.Equal(CodedLegend, Verbatim.Legend(shown));
    }

    /// <remarks>
    /// Only what is plain in the alphabet a message is written in shows as itself, so a letter from an alphabet the
    /// bot has no list of, a small capital or IPA form of a letter, and a sign that passes for an ASCII one are shown
    /// as their code, while the character each passes for is not.
    /// </remarks>
    [Theory]
    [InlineData("\uA4D4he end", 0xA4D4, "T")]
    [InlineData("g\u1D0Fod", 0x1D0F, "o")]
    [InlineData("g\u2C9Fod", 0x2C9F, "o")]
    [InlineData("\u0261ood", 0x0261, "g")]
    [InlineData("a \u01C0 b", 0x01C0, "|")]
    [InlineData("wow\u01C3", 0x01C3, "!")]
    [InlineData("\u07C0k", 0x07C0, "O")]
    [InlineData("\u212Bngstrom", 0x212B, "\u00C5")]
    [InlineData("a 2\u00D73 rug", 0x00D7, "x")]
    [InlineData("2\u00D73", 0x00D7, "x")]
    [InlineData("a\u201Ab", 0x201A, ",")]
    [InlineData("a\u4E00b", 0x4E00, "-")]
    [InlineData("y\u275Ball", 0x275B, "'")]
    [InlineData("bu\u017F", 0x017F, "s")]
    [InlineData("\u0133s", 0x0133, "ij")]
    [InlineData("room \u01B7", 0x01B7, "3")]
    [InlineData("room \u021C", 0x021C, "3")]
    [InlineData("bring \u01BC", 0x01BC, "5")]
    [InlineData("room \u0222", 0x0222, "8")]
    [InlineData("\u0196ate", 0x0196, "l")]
    [InlineData("a \u268C b", 0x268C, "=")]
    [InlineData("a \u2613 b", 0x2613, "x")]
    [InlineData("a \u2715 b", 0x2715, "x")]
    [InlineData("it\u2019s", 0x2019, "'")]
    [InlineData("say \u201Chi", 0x201C, "\"")]
    [InlineData("say \U0001F676hi", 0x1F676, "\"")]
    [InlineData("\u0406\u0441\u0442\u043E\u0440\u0438\u044F \u04C0", 0x04C0, "\u0406")]
    [InlineData("\u0645\u0631\u062D\u0628\u0627\u066C", 0x066C, ",")]
    [InlineData("\u0645\u0631\u062D\u0628\u0627 \u0669", 0x0669, "9")]
    [InlineData("\u05E9\u05DC\u05D5\u05DD\u05F3", 0x05F3, "'")]
    [InlineData("\u03BA\u03B1\u03BB\u03B7\u1FBD", 0x1FBD, "'")]
    [InlineData("\u043F\u0440\u0438\u0432\u0435\u0442\u037E", 0x037E, ";")]
    [InlineData("\u0645\u0631\u062D\u0628\u0627\u0640\u0640", 0x0640, "")]
    [InlineData("\u0E23\u0E32\u0E04\u0E32 \u0E3F5", 0x0E3F, "")]
    [InlineData("\u03BA\u03B1\u03BB\u03B7 \u03E9", 0x03E9, "2")]
    [InlineData("\u05E9\u05DC\u05D5\u05DD \u05F0", 0x05F0, "\u05D5\u05D5")]
    public void ACharacterThatIsNotPlainWhereItIsWrittenIsShownAsItsCode(string written, int codePoint, string passesFor)
    {
        var shown = Shown(written);

        Assert.Contains(Code(codePoint), shown);
        Assert.Equal(CodedLegend, Verbatim.Legend(shown));
        Assert.Empty(Verbatim.Legend(Shown(written.Replace(char.ConvertFromUtf32(codePoint), passesFor))));
    }

    /// <remarks>
    /// A mark written into the text would otherwise pass for one of the marks, or for the start or end of a code.
    /// </remarks>
    [Theory]
    [InlineData("\u2423")]
    [InlineData("\u2424")]
    [InlineData("\u2039")]
    [InlineData("\u203A")]
    [InlineData("\uFFFD")]
    public void AMarkWrittenIntoTheTextIsShownAsItsCode(string mark)
    {
        var shown = Shown($"a{mark}b");

        Assert.Equal($"a{Code(char.ConvertToUtf32(mark, 0))}b", shown);
        Assert.Equal(CodedLegend, Verbatim.Legend(shown));
    }

    [Fact]
    public void EveryLetterOfAWordFromAnotherAlphabetIsShownAsItsCode()
    {
        var shown = Shown("see \u0442\u0435\u0441\u0442 there");

        Assert.Equal($"see {Code(0x0442)}{Code(0x0435)}{Code(0x0441)}{Code(0x0442)} there", shown);
    }

    /// <remarks>
    /// Only letters of another alphabet than most of the message are lookalikes, so a message in one language
    /// reads as written.
    /// </remarks>
    [Theory]
    [InlineData("\u041F\u0440\u0438\u0432\u0435\u0442, \u043C\u0438\u0440")]
    [InlineData("\u0393\u03B5\u03B9\u03AC \u03C3\u03BF\u03C5")]
    [InlineData("\u65E5\u672C\u8A9E\u3067\u3059\u3002")]
    [InlineData("\uC548\uB155\uD558\uC138\uC694")]
    [InlineData("\u05E9\u05DC\u05D5\u05DD")]
    [InlineData("\u0645\u0631\u062D\u0628\u0627")]
    [InlineData("\u0928\u092E\u0938\u094D\u0924\u0947")]
    [InlineData("\u0E2A\u0E27\u0E31\u0E2A\u0E14\u0E35")]
    [InlineData("Aaa")]
    [InlineData("\u0410\u043B\u043B\u0435\u044F")]
    [InlineData("Zzz")]
    public void TextInOneAlphabetReadsAsWritten(string written)
    {
        Assert.Equal(written, Shown(written));
    }

    /// <remarks>
    /// The price of that rule: in a message mostly in another alphabet, the plain Latin letters are the ones that
    /// could have been swapped in, so they are the ones shown as code.
    /// </remarks>
    [Fact]
    public void InAMessageMostlyInAnotherAlphabetItIsTheLatinLettersThatAreShownAsCode()
    {
        var shown = Shown("\u0412\u0441\u0442\u0440\u0435\u0447\u0430 \u0432 Discord");

        Assert.StartsWith("\u0412\u0441\u0442\u0440\u0435\u0447\u0430 \u0432 ", shown);
        Assert.EndsWith(Code('D') + Code('i') + Code('s') + Code('c') + Code('o') + Code('r') + Code('d'), shown);
    }

    /// <remarks>
    /// The requester's name follows every message they send, and is no more a word from another alphabet than the
    /// message's than the message is one from the name's.
    /// </remarks>
    [Fact]
    public void EachPartIsReadByItsOwnAlphabet()
    {
        var nameInCyrillic = new Passage("Meet at nine", "\n-# Borne at the behest of ", "\u0412\u0435\u0440\u0430", ".");
        var messageInCyrillic = new Passage("\u0414\u043E \u0432\u0441\u0442\u0440\u0435\u0447\u0438", "\n-# Borne at the behest of ", "Venom", ".");

        Assert.Equal("Meet at nine\n" + @"\-\# Borne at the behest of " + "\u0412\u0435\u0440\u0430" + @"\.", Verbatim.Show(nameInCyrillic));
        Assert.Equal(messageInCyrillic.Text.Replace("-#", @"\-\#").Replace(".", @"\."), Verbatim.Show(messageInCyrillic));
        Assert.Contains(Code(0x0412), Verbatim.Show(nameInCyrillic.Text));
        Assert.Contains(Code(0x0414), Verbatim.Show(messageInCyrillic.Text));
    }

    [Fact]
    public void OrdinaryTextIsLeftAlone()
    {
        const string written = "Good morning, Duke. \u00C7a va? \U0001F44B\nSee you at nine! \u201ECaf\u00E9\u00BB \u2013 \u20AC5 \u2022 20\u00B0 \u2B50 \u2764 \u2194";

        Assert.Equal(written, Unescaped(Shown(written)));
    }

    /// <remarks>
    /// The price of showing every character that would show as nothing: an emoji built with a joiner or a
    /// variation selector shows it.
    /// </remarks>
    [Fact]
    public void AnEmojiBuiltWithAnUnseenCharacterShowsIt()
    {
        Assert.Equal($"\u2764{Code(0xFE0F)}", Shown("\u2764\uFE0F"));
    }

    [Fact]
    public void TheLegendNamesEveryKindOfMarkTheTextHasOnceAndInOrder()
    {
        var shown = Verbatim.Show("p\u0430y   me\u200B\u200B\n\n\nlater \u0430");

        Assert.Equal(UnseenLegend + SpaceLegend + BreakLegend + CodedLegend, Verbatim.Legend(shown));
    }

    [Fact]
    public void WhereSomethingGoesIsShownAsWrittenToo()
    {
        Assert.Equal(@"to \#\<\#123\> in The " + "\u2423" + "Side Quest", Verbatim.Show("to #<#123> in The  Side Quest"));
    }

    /// <remarks>
    /// Each mark and code reads back into what was written, so two texts that differ are never shown as the same
    /// characters.
    /// </remarks>
    [Theory]
    [InlineData("plain words")]
    [InlineData("  spaces at the edges and  between  ")]
    [InlineData("\n\nbreaks\n\n\naround\n")]
    [InlineData("\u2423 \u2424 \u2039U+200B\u203A \uFFFD")]
    [InlineData(@"\*not bold\* \\ and U+200B")]
    [InlineData("a\u200Bb \u0430 \U000E0041 \t x")]
    public void WhatIsShownReadsBackAsWritten(string written)
    {
        Assert.Equal(written, VerbatimReader.AsWritten(Verbatim.Chunks(written)));
    }

    [Fact]
    public void ALongTextReadsBackAsWritten()
    {
        var written = string.Concat(Enumerable.Repeat("a  b\n\n\u200B c ", 400));

        var chunks = Verbatim.Chunks(written);

        Assert.True(chunks.Count > 1, "the fixture must need more than one piece, or this asserts nothing");
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 2000));
        Assert.Equal(written, VerbatimReader.AsWritten(chunks));
    }

    /// <remarks>
    /// Discord drops the spaces and line breaks at either end of a message, so one that a split leaves at the edge
    /// of a piece is marked.
    /// </remarks>
    [Fact]
    public void ASpaceASplitLeavesAtTheEdgeIsMarked()
    {
        var chunks = Verbatim.Chunks(new string('x', 1999) + " y");

        Assert.Equal([new string('x', 1999) + "\u2423", "y"], chunks);
        Assert.Equal(SpaceLegend, Verbatim.Legend(chunks));
    }

    [Fact]
    public void ALineBreakASplitLeavesAtTheEdgeIsMarked()
    {
        var chunks = Verbatim.Chunks(new string('x', 1999) + "\ny");

        Assert.Equal([new string('x', 1999), "\u2424\ny"], chunks);
        Assert.Equal(BreakLegend, Verbatim.Legend(chunks));
    }

    /// <remarks>
    /// The mark makes a piece longer, so the split leaves room for it.
    /// </remarks>
    [Fact]
    public void APieceWithAMarkedEdgeStillFits()
    {
        var chunks = Verbatim.Chunks(new string('x', 1998) + "\n\u200B");

        Assert.Equal([new string('x', 1998) + "\u2424\n", Code(0x200B)], chunks);
    }

    [Fact]
    public void APieceThatStartsWithAMarkedBreakStillFits()
    {
        var chunks = Verbatim.Chunks(new string('x', 1999) + "\n" + new string('y', 1999));

        Assert.Equal([new string('x', 1999), "\u2424\n" + new string('y', 1998), "y"], chunks);
    }

    /// <remarks>
    /// A mark written twice over can draw as once, so how many were written could carry a bit.
    /// </remarks>
    [Fact]
    public void AMarkWrittenTwiceOverIsShownAsItsCode()
    {
        Assert.Equal("\u0E01\u0E48" + Code(0x0E48), Shown("\u0E01\u0E48\u0E48"));
        Assert.Equal("\u0E01\u0E48\u0E35", Shown("\u0E01\u0E48\u0E35"));
    }

    [Theory]
    [InlineData("Meet at nine", "Latin")]
    [InlineData("\u0441\u043E\u0440\u0443", "Cyrillic")]
    [InlineData("123", null)]
    public void TheAlphabetOfATextIsTheOneMostOfItsLettersAreIn(string text, string? alphabet)
    {
        Assert.Equal(alphabet, Verbatim.AlphabetOf(text));
    }

    /// <remarks>
    /// A piece that ended on a backslash would leave the next one starting with formatting nothing escapes.
    /// </remarks>
    [Fact]
    public void NoPieceIsTooLongOrEndsInsideAnEscape()
    {
        var written = "a" + new string('|', 1500);

        var chunks = Verbatim.Chunks(written);

        Assert.True(chunks.Count > 1, "the fixture must need more than one piece, or this asserts nothing");
        Assert.All(chunks, chunk => Assert.InRange(chunk.Length, 1, 2000));
        Assert.Equal(written, VerbatimReader.AsWritten(chunks));
    }

    [Fact]
    public void NoPieceEndsInsideACode()
    {
        var written = "a" + string.Concat(Enumerable.Repeat("\u212A", 300));

        var chunks = Verbatim.Chunks(written);

        Assert.True(chunks.Count > 1, "the fixture must need more than one piece, or this asserts nothing");
        Assert.All(chunks.Skip(1), chunk => Assert.StartsWith("\u2039U+", chunk));
    }

    [Fact]
    public void AMessageOfExactlyTheLimitIsOnePiece()
    {
        var written = new string('x', 2000);

        Assert.Equal(written, Shown(written));
    }

    [Fact]
    public void NoPieceSplitsACharacter()
    {
        var written = new string('x', 1999) + "\U0001F44B";

        var chunks = Verbatim.Chunks(written);

        Assert.Equal(2, chunks.Count);
        Assert.Equal("\U0001F44B", chunks[1]);
    }
}
