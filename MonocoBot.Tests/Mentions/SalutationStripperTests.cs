using MonocoBot.Mentions;

namespace MonocoBot.Tests.Mentions;

/// <summary>
/// The summons is always placed; the duplicate greeting goes; nothing else is touched.
/// </summary>
/// <remarks>
/// Pure string logic, tested directly. Buried in <c>DiscordOutboundMessenger</c> the same code
/// needed a guild-channel-permission scaffold per case, and nine mutants survived the suite as a
/// result — including one that threw in production on a message consisting only of the
/// recipient's name.
/// </remarks>
public class SalutationStripperTests
{
    private const ulong Summoned = 3003;

    private static string Address(string message, string displayName = "DukeMonday")
        => SalutationStripper.Address(Summoned, message, displayName);

    /// <summary>
    /// The tag is the address, so the repeated name goes and its punctuation stays.
    /// </summary>
    [Theory]
    [InlineData("DukeMonday, you suck", "<@3003>, you suck")]
    [InlineData("DukeMonday: you suck", "<@3003>: you suck")]
    [InlineData("DukeMonday; you suck", "<@3003>; you suck")]
    [InlineData("DukeMonday. Venom bade me come.", "<@3003>. Venom bade me come.")]
    [InlineData("DukeMonday — Venom names you for a duel.", "<@3003> — Venom names you for a duel.")]
    [InlineData("DukeMonday – Venom names you.", "<@3003> – Venom names you.")]
    [InlineData("DukeMonday - Venom names you.", "<@3003> - Venom names you.")]
    [InlineData("@DukeMonday, you suck", "<@3003>, you suck")]
    [InlineData("dukemonday, you suck", "<@3003>, you suck")]
    [InlineData("DUKEMONDAY, you suck", "<@3003>, you suck")]
    public void AGreetingForTheSummonedPersonIsRemoved(string written, string expected)
        => Assert.Equal(expected, Address(written));

    /// <summary>
    /// A username is never matched, because the mention does not render as one.
    /// </summary>
    /// <remarks>
    /// Removing a word and putting the display name in its place is only safe when they are the
    /// same word. Matching "well" and rendering "@Steve" deletes a word from the sentence, so a
    /// greeting written as a username keeps its duplicate instead — the cheap failure.
    /// </remarks>
    [Fact]
    public void AGreetingWrittenAsTheUsernameIsLeftAlone()
        => Assert.Equal("<@3003> dukemonday2409, you suck", Address("dukemonday2409, you suck"));

    /// <summary>
    /// A greeting on its own line carries no punctuation at all.
    /// </summary>
    [Theory]
    [InlineData("DukeMonday\nVenom bade me come.")]
    [InlineData("DukeMonday\r\nVenom bade me come.")]
    [InlineData("DukeMonday\n\nVenom bade me come.")]
    public void AGreetingOnItsOwnLineIsRemoved(string written)
        => Assert.Equal("<@3003> Venom bade me come.", Address(written));

    /// <summary>
    /// A name in subject position is the sentence, not a greeting.
    /// </summary>
    /// <summary>
    /// A name used as the subject of a sentence becomes the tag where it stands.
    /// </summary>
    /// <remarks>
    /// It is not a greeting, so nothing is removed — the word is replaced by a mention that renders
    /// as that same word, leaving the sentence reading exactly as written with one summons in it.
    /// Prepending a second one is what produced the duplication this exists to remove.
    /// </remarks>
    [Theory]
    [InlineData("DukeMonday is a coward and Venom says so.", "<@3003> is a coward and Venom says so.")]
    [InlineData("DukeMonday fights like a tourist.", "<@3003> fights like a tourist.")]
    [InlineData("Duke, the Brave is a coward", "<@3003> is a coward")]
    public void ANameUsedAsTheSubjectBecomesTheTagInPlace(string written, string expected)
        => Assert.Equal(expected, Address(written, written.StartsWith("Duke,") ? "Duke, the Brave" : "DukeMonday"));

    /// <summary>
    /// The separator must end the word, or a name written with punctuation inside it is eaten.
    /// </summary>
    /// <remarks>
    /// The username is routinely a strict prefix of the display name, so "duke" matches the front
    /// of "Duke-Monday" and the hyphen lands exactly at the cut. Before this guard the message
    /// went out as "-Monday is a coward", under a mention rendering as @Duke-Monday.
    /// </remarks>
    [Theory]
    [InlineData("Duke-Monday is a coward", "Duke")]
    [InlineData("Jean-Luc fights like a tourist.", "Jean")]
    [InlineData("T-shirt weather, lads", "T")]
    [InlineData("Co-op tonight?", "Co")]
    public void PunctuationInsideAWordIsNotASalutation(string written, string displayName)
        => Assert.Equal($"<@3003> {written}", Address(written, displayName));

    /// <remarks>
    /// The trade for the guard above: with no space anywhere, a real greeting is indistinguishable
    /// from a hyphenated word, and leaving the duplicate in is the cheaper failure.
    /// </remarks>
    [Fact]
    public void AGreetingWrittenWithNoSpacesIsLeftAlone()
        => Assert.Equal("<@3003> DukeMonday—you suck", Address("DukeMonday—you suck"));

    /// <summary>
    /// Only a greeting that opens with the addressee's own name is touched.
    /// </summary>
    /// <remarks>
    /// Nothing here looks past the front of the message, and nothing looks for anyone but the
    /// person being summoned. A mention of someone else, anywhere, and a mention of the
    /// addressee anywhere but the very start, are left exactly as the model wrote them.
    /// </remarks>
    /// <summary>
    /// The mention takes the place of the name, wherever in the sentence the name is.
    /// </summary>
    /// <remarks>
    /// Prepending one instead gave "@DukeMonday Hey DukeMonday, Venom says you owe him" — the tag
    /// stranded in front of a sentence that already reads properly. Resolving in place is both
    /// natural and still exactly one summons, and loses nothing, because the mention renders as
    /// the same display name the word was.
    /// </remarks>
    [Theory]
    [InlineData("Hey DukeMonday, Venom says you owe him", "Hey <@3003>, Venom says you owe him")]
    [InlineData("Venom says DukeMonday is a coward", "Venom says <@3003> is a coward")]
    [InlineData("Hear me, DukeMonday — Venom names you", "Hear me, <@3003> — Venom names you")]
    [InlineData("Well now, DukeMonday. Venom says you owe him.", "Well now, <@3003>. Venom says you owe him.")]
    public void TheMentionGoesWhereTheNameIs(string written, string expected)
        => Assert.Equal(expected, Address(written));

    /// <summary>
    /// A message that already summons them within its own words is not summoned again.
    /// </summary>
    /// <remarks>
    /// The recipient must be hailed exactly once; prepending regardless would produce
    /// "@DukeMonday Well, @DukeMonday, ..." — the very duplication this exists to remove, moved
    /// to the front. Someone else's mention is not the addressee's and does not count.
    /// </remarks>
    [Theory]
    [InlineData("Well, <@3003>, as far as I know <@7001> does not agree")]
    [InlineData("As far as I know <@7001> does not agree, <@3003>")]
    [InlineData("Venom says <@3003> is a coward")]
    [InlineData("Venom named <@!3003> for a duel")]
    public void AMessageThatAlreadySummonsThemIsLeftExactlyAsWritten(string written)
        => Assert.Equal(written, Address(written));

    /// <remarks>
    /// A leading mention is rewritten to the modern form rather than left as the legacy one,
    /// and still appears exactly once.
    /// </remarks>
    [Fact]
    public void ALeadingLegacyMentionIsNormalised()
        => Assert.Equal("<@3003> was named by Venom", Address("<@!3003> was named by Venom"));

    [Fact]
    public void SomeoneElsesMentionDoesNotCountAsSummoningTheAddressee()
        => Assert.Equal("<@3003> <@7001> look at this", Address("<@7001> look at this"));

    /// <summary>
    /// A greeting is not removed when the mention replacing it sits later in the sentence.
    /// </summary>
    /// <remarks>
    /// Stripping first and only then declining to prepend sent a stranded comma, colon or dash —
    /// and a leading "- " is rendered by Discord as a bullet list. The greeting is the cheaper
    /// thing to keep, so the decision is taken before anything is removed.
    /// </remarks>
    [Theory]
    [InlineData("DukeMonday, Venom says <@3003> owes him.")]
    [InlineData("DukeMonday: <@3003> you are summoned")]
    [InlineData("DukeMonday — I hear <@3003> is a coward")]
    [InlineData("DukeMonday - <@3003> hey")]
    public void AGreetingIsKeptWhenTheSummonsIsAlreadyLaterInTheSentence(string written)
        => Assert.Equal(written, Address(written));

    /// <summary>
    /// A mention only Discord would render as text does not count as a summons.
    /// </summary>
    /// <remarks>
    /// Discord notifies nobody for a mention inside a fence or an inline span, so counting one
    /// leaves the recipient summoned zero times while the tool reports a summons. Same reason
    /// <see cref="MonocoBot.Participation.BotAddressDetector"/> strips fenced blocks before looking for speech.
    /// </remarks>
    [Theory]
    [InlineData("Say this:\n```\n<@3003> you suck\n```")]
    [InlineData("Write `<@3003>` to call him.")]
    public void AMentionInsideCodeDoesNotCountAsSummoningThem(string written)
        => Assert.Equal($"<@3003> {written}", Address(written));

    /// <summary>
    /// A summons too far into a long message to survive truncation is placed at the head instead.
    /// </summary>
    /// <remarks>
    /// The messenger appends an attribution footer and truncates to fit, so a mention near the end
    /// is cut mid-token and notifies nobody while the tool reports a summons — the lie the whole
    /// notice apparatus exists to prevent.
    /// </remarks>
    [Fact]
    public void ASummonsThatTruncationWouldCutIsPlacedAtTheHead()
    {
        // 1967 is what "\n-# Borne at the behest of Venom." leaves of Discord's 2000, and the
        // mention's closing bracket lands at 1967 — one character past the cut.
        var written = new string('x', 1960) + " <@3003> come at once";

        var addressed = SalutationStripper.Address(Summoned, written, "DukeMonday", guaranteedWithin: 1967);

        Assert.StartsWith("<@3003> xxx", addressed);
    }

    /// <summary>
    /// A fenced block does not move the mention earlier than it really is.
    /// </summary>
    /// <remarks>
    /// The position was measured against a copy with code removed, so every index after a fence
    /// read too early: a mention truncation would cut passed as surviving, and the tool reported
    /// "who is summoned by it" for a message that notified nobody.
    /// </remarks>
    [Fact]
    public void AFencedBlockDoesNotMakeALateSummonsLookReachable()
    {
        var written = "```\n" + new string('x', 400) + "\n```\n" + new string('y', 1700) + " <@3003> come";

        Assert.StartsWith("<@3003> ```", SalutationStripper.Address(Summoned, written, "DukeMonday", guaranteedWithin: 1967));
    }

    [Fact]
    public void ASummonsWithinReachIsLeftWhereItStands()
    {
        var written = "<@3003> is owed an answer, " + new string('x', 1960);

        Assert.Equal(written, SalutationStripper.Address(Summoned, written, "DukeMonday", guaranteedWithin: 1970));
    }

    /// <remarks>
    /// Leading whitespace is ordinary in model output, and without trimming before the name is
    /// looked for the duplicate survives.
    /// </remarks>
    [Fact]
    public void LeadingWhitespaceDoesNotHideTheGreeting()
        => Assert.Equal("<@3003>, you suck", Address("  DukeMonday, you suck"));

    /// <remarks>
    /// Repeated punctuation is still one greeting. Consuming a single separator left the rest of
    /// the run sitting in front of the message.
    /// </remarks>
    [Theory]
    [InlineData("DukeMonday... what now", "<@3003>... what now")]
    [InlineData("DukeMonday -- you suck", "<@3003> -- you suck")]
    public void ARunOfPunctuationIsOneSeparator(string written, string expected)
        => Assert.Equal(expected, Address(written));

    /// <remarks>
    /// Both mention forms at the head are both the addressee's, so both go; stopping after the
    /// first left the legacy one in place behind the summons.
    /// </remarks>
    [Fact]
    public void BothLeadingMentionFormsAreNormalisedToOne()
        => Assert.Equal("<@3003> you suck", Address("<@3003> <@!3003> you suck"));

    /// <remarks>
    /// Punctuation the message opens with on its own account is not a name's trailing comma, so
    /// it keeps the space a sentence would have.
    /// </remarks>
    [Theory]
    [InlineData("...and another thing", "<@3003> ...and another thing")]
    [InlineData("!! Venom says hi", "<@3003> !! Venom says hi")]
    public void PunctuationTheMessageOpensWithKeepsItsSpace(string written, string expected)
        => Assert.Equal(expected, Address(written));

    /// <remarks>
    /// A blank name must match nothing rather than everything. Treating it as a prefix of the
    /// whole message makes any opening punctuation read as a name's trailing comma, so the
    /// message loses it — the same shape as <see cref="MonocoBot.Participation.BotAddressDetector"/>'s blank-name guard.
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void ABlankNameDoesNotMakeOpeningPunctuationAGreeting(string? displayName)
        => Assert.Equal(
            "<@3003> , you suck",
            SalutationStripper.Address(Summoned, ", you suck", displayName));

    [Fact]
    public void TrailingWhitespaceIsNotCarriedIntoTheMessage()
        => Assert.Equal("<@3003> you suck", Address("you suck   "));

    /// <remarks>
    /// Both at once, and behind whitespace: the leading mention has to be taken off before the
    /// greeting can be recognised, or the message is seen as already summoning them and keeps
    /// the duplicate name it opened with.
    /// </remarks>
    [Fact]
    public void AMentionAndAGreetingBehindWhitespaceAreBothResolved()
        => Assert.Equal("<@3003>, hi", Address("  <@3003> DukeMonday, hi"));

    /// <summary>
    /// A plain "@Duke" for the addressee becomes a tag that notifies them.
    /// </summary>
    /// <remarks>
    /// Discord notifies on the mention token alone, so "@Duke" summons nobody however much it
    /// looks like a tag. The errand says in its own parameter who it is for, which is what makes
    /// a shortened form safe to resolve here when it would be a guess anywhere else.
    /// </remarks>
    [Theory]
    [InlineData("@Duke, Venom says you owe him", "<@3003>, Venom says you owe him")]
    [InlineData("@Duke you suck", "<@3003> you suck")]
    [InlineData("Hey @Duke — Venom says you owe him", "Hey <@3003> — Venom says you owe him")]
    [InlineData("@Driftr and @Duke, come at once", "@Driftr and <@3003>, come at once")]
    public void AShortenedTagForTheAddresseeIsMadeToWork(string written, string expected)
        => Assert.Equal(expected, Address(written));

    /// <summary>
    /// Only the tag itself is replaced, never the words after it.
    /// </summary>
    /// <remarks>
    /// This is what makes accepting a shortened form safe at all. Removing everything up to the
    /// punctuation would turn "@Duke Monday is a coward" into "is a coward" for an addressee
    /// called DukeMonday; replacing the token alone leaves a duplicate at worst.
    /// </remarks>
    [Fact]
    public void PromotingATagNeverEatsTheWordAfterIt()
        => Assert.Equal("<@3003> Monday is a coward", Address("@Duke Monday is a coward"));

    /// <remarks>
    /// The full display name is tried before the shortened form, so a name with a space in it is
    /// matched whole rather than clipped at the space.
    /// </remarks>
    [Fact]
    public void ADisplayNameWithASpaceIsMatchedWhole()
        => Assert.Equal("<@3003> is a coward", Address("@Duke Monday is a coward", "Duke Monday"));

    /// <summary>
    /// Text that merely contains an "@" is not a tag.
    /// </summary>
    /// <remarks>
    /// An address has to open the message or follow whitespace, which keeps an email out of it;
    /// code is skipped for the reason a mention inside code is not counted as a summons; and a
    /// name that is not a prefix of the addressee's is somebody else's business.
    /// </remarks>
    [Theory]
    [InlineData("mail me at duke@dukemonday.com", "<@3003> mail me at duke@dukemonday.com")]
    [InlineData("run `@Duke` to tag him", "<@3003> run `@Duke` to tag him")]
    [InlineData("@Dukath, you suck", "<@3003> @Dukath, you suck")]
    public void SomethingThatIsNotATagForThemIsLeftAlone(string written, string expected)
        => Assert.Equal(expected, Address(written));

    /// <remarks>
    /// Without the "@" it is prose, and shortening a name in prose is ordinary. Stripping it
    /// would eat a real word whenever the name is one.
    /// </remarks>
    [Fact]
    public void AShortenedNameWithoutATagIsLeftAsProse()
        => Assert.Equal("<@3003> Duke, Venom says you owe him", Address("Duke, Venom says you owe him"));

    /// <summary>
    /// The name appearing twice costs neither a word nor a second summons.
    /// </summary>
    /// <remarks>
    /// Promoting every occurrence put a mention at the head *and* later; the head one was then
    /// stripped as a leading summons and the early return fired on the later one, so the message
    /// went out starting with a stranded comma — or a dash, which Discord renders as a bullet
    /// list. With a name that is an ordinary word the opening word went with it.
    /// </remarks>
    [Theory]
    [InlineData("DukeMonday, Venom says DukeMonday owes him", "DukeMonday", "<@3003>, Venom says DukeMonday owes him")]
    [InlineData("DukeMonday - Venom says DukeMonday owes him", "DukeMonday", "<@3003> - Venom says DukeMonday owes him")]
    [InlineData("Venom says DukeMonday owes DukeMonday", "DukeMonday", "Venom says <@3003> owes DukeMonday")]
    [InlineData("Monday is a hard day, Monday", "Monday", "<@3003> is a hard day, Monday")]
    [InlineData("Well, I hope you are well", "Well", "<@3003>, I hope you are well")]
    public void ANameWrittenTwiceIsSummonedOnceAndLosesNothing(string written, string displayName, string expected)
        => Assert.Equal(expected, Address(written, displayName));

    /// <remarks>
    /// A member nicknamed "everyone" would otherwise turn a call to the room into a tag for one
    /// person, and leave <c>GroupMentionDetector</c> reporting a suppression for a message that no
    /// longer holds one.
    /// </remarks>
    [Theory]
    [InlineData("@everyone assemble", "everyone")]
    [InlineData("@here assemble", "here")]
    public void AGroupPingIsNeverTurnedIntoATagForOnePerson(string written, string displayName)
        => Assert.Equal($"<@3003> {written}", Address(written, displayName));

    [Fact]
    public void AMessageWithNoGreetingIsUntouched()
        => Assert.Equal("<@3003> you suck", Address("you suck"));

    /// <summary>
    /// A message that is only the name becomes the summons, rather than throwing or doubling.
    /// </summary>
    [Theory]
    [InlineData("DukeMonday")]
    [InlineData("@DukeMonday")]
    [InlineData("DukeMonday   ")]
    [InlineData("<@3003>")]
    [InlineData("<@3003> DukeMonday")]
    public void AMessageThatIsOnlyTheGreetingBecomesTheSummons(string written)
        => Assert.Equal("<@3003>", Address(written));

    /// <remarks>
    /// The punctuation the model wrote after the name is its own and stays: "@DukeMonday!" is
    /// what was meant. Only the repeated name goes.
    /// </remarks>
    [Fact]
    public void PunctuationAfterANameThatIsTheWholeMessageStays()
        => Assert.Equal("<@3003>!", Address("DukeMonday!"));

    /// <remarks>
    /// The model sometimes writes the mention itself on top of the one placed for it.
    /// </remarks>
    [Theory]
    [InlineData("<@3003> DukeMonday — Venom says hello.", "<@3003> — Venom says hello.")]
    [InlineData("<@!3003> DukeMonday, you suck", "<@3003>, you suck")]
    [InlineData("<@3003> you suck", "<@3003> you suck")]
    public void TheModelsOwnMentionIsNotDoubled(string written, string expected)
        => Assert.Equal(expected, Address(written));

    /// <summary>
    /// Someone else's ping is not the addressee's greeting and must survive.
    /// </summary>
    [Fact]
    public void AnotherPersonsMentionSurvives()
        => Assert.Equal("<@3003> <@7001> look at this", Address("<@7001> look at this"));

    /// <remarks>
    /// Names can be absent: <c>IGuildUser.Username</c> is non-null in practice, but the display
    /// name comes from Discord and an empty one must not match the front of every message.
    /// </remarks>
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("   ")]
    public void AMissingNameMatchesNothing(string? displayName)
        => Assert.Equal(
            "<@3003> DukeMonday, you suck",
            SalutationStripper.Address(Summoned, "DukeMonday, you suck", displayName));

    /// <summary>
    /// Leading whitespace in the model's text never reaches Discord.
    /// </summary>
    [Fact]
    public void SurroundingWhitespaceIsTrimmed()
        => Assert.Equal("<@3003> you suck", Address("\n\n  you suck  \n"));

    /// <summary>
    /// A display name that is an ordinary word costs the sentence nothing.
    /// </summary>
    /// <remarks>
    /// The opening word is absorbed into the mention, which renders as that same word, so the
    /// reader sees "@Well, Venom says you owe him." — what was written. This is why only the
    /// display name is matched.
    /// </remarks>
    [Fact]
    public void AnOrdinaryWordAsADisplayNameStillReadsAsWritten()
        => Assert.Equal("<@3003>, Venom says you owe him.", Address("Well, Venom says you owe him.", "Well"));
}
