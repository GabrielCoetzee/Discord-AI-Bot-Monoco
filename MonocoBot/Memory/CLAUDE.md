# Memory

Long-term facts about people and servers, kept in Blob storage. Rules that span features are in `ARCHITECTURE.md` at the repo root.

- **MemoryTools** — `Remember`, `Recall`, `Forget`. Reads the requester from the ambient context, never from a model-supplied argument. `Remember` refuses outright on an unprompted turn — see **Unprompted participation** for why passive learning was removed rather than rescoped.
- **BlobMemoryStore** (`IMemoryStore`) keeps facts in a `BlobJsonDocumentStore<T>`, whose `MutateAsync` may run a callback more than once; what that demands of the callbacks here, and the two bugs it caused, are in `Storage/CLAUDE.md`.

### Memory model

Two scopes, and one invariant worth protecting:

- **User scope** — facts about a person, which follow them across channels.
- **Guild scope** — facts shared server-wide.
- **Invariant: facts learned in a DM are stored with `IsPrivate: true` and never surface in a public channel.** This is enforced in three independent places, and each must stay:
  - *Write side* — `MemoryTools.Remember` sets `IsPrivate: !storeToGuild && context.IsDirectMessage`, so a private fact can only ever land in User scope.
    `BlobMemoryStore.AddAsync` holds the same line in what a write reports back. A write matches as a duplicate only what a read in the same place could show, so a public write never confirms a private fact, and it evicts only facts of its own kind (see the cap below). Before, a public `Remember` on a subject at the cap evicted the oldest fact whatever its privacy and handed its text to a public turn, and "Already remembered" confirmed in public something said only in a DM. The store takes a write's `IsPrivate` to mean it was made in a DM, which `Remember` guarantees; a way to keep a fact private from a channel would need rules of its own.
  - *Read side* — `ConversationBuilder.LoadMemoriesAsync` applies one visibility rule across **every** scope, and `MemoryTools` filters `IsPrivate` on the user, guild, and delete paths. Do not special-case guild scope as "always public" and skip the filter; the read-side check must hold on its own, without relying on how the data got there.
  - *Delete side* — `Forget` only matches private entries inside a DM. In a public channel the reported count would itself confirm that a privately-told fact exists.
    The forget command (`clear`, `reset`, `forget me`) is another way in: it deletes every fact filed in the requester's own scope, private ones included, because that is what was asked, while what they shared with the server stays. So its reply is what is guarded: outside a DM, `ForgetConfirmation` names no count, claims no more than was struck, and reads the same whether anything was removed, since either would tell the channel how much was said in private. It used to post the count wherever the command was typed.
    **Accepted residue:** the text is constant but the work is not. A removal also uploads the whole memory document, and the ❌ reply for a failed write is reachable only when something matched, so a channel could in principle tell none from some by timing or by failure. One sample against network jitter makes that impractical.
- `Recall` on another user hard-codes `includePrivate: false` and never returns their private facts.

`MemoryVisibilityTests` guards this by feeding the read path a private *guild-scope* entry that the write path would never produce. Keep it — it is what distinguishes an enforced invariant from an accidental one.

Oldest facts are evicted per subject past `MaxMemoriesPerSubject`, counted apart for public and private facts, so a subject holds at most that many of each. Do not merge the two counts. A public write cannot evict a private fact, so a shared cap must either refuse it, which tells the channel the subject is full of private facts, or let the subject grow, which it does without limit once DM writes outnumber public ones. And a DM write that evicted a public fact would let anyone who `Recall`s the subject before and after see it go, and learn that something was said in private. `MemoryWriteResult.Stored` is `false` when a duplicate fact was rejected; report that honestly rather than claiming it was saved.

### Unprompted participation

- **The bot does not write anything to memory on an unprompted turn.** `Remember` is withheld from the ambient tool set *and* refuses on its own when `MessageContext.IsUnprompted`, the same two-sided enforcement the DM-privacy invariant uses: the rule has to hold without depending on which tool set a caller passed.
  Passive learning was built and then taken back out, so do not restore it without reading this. A fact nobody asked to be kept has no owner. Filing it under the triggering speaker — whoever merely spoke last — puts one person's claim about another in the subject's memory and records them as having requested it. Filing it in Guild scope instead is worse: `ConversationBuilder.LoadMemoriesAsync` injects **every** guild entry whenever `GuildId is not null`, with no regard for which channel it came from, so anything overheard in a channel missing from the denylist becomes readable from every other channel — automatically, with nobody choosing to share it. `RecallUserAsync` also reads User scope only, so the bot would answer "nothing is remembered about Duke" while that same reply's live context already held the fact.
  The DM-privacy invariant does not cover any of this: what widens here is cross-channel exposure *within* a guild, which that invariant never addressed.

### Testing

Tests cover MemoryTools and ConversationBuilder (scoping and the DM-privacy invariant), ForgetConfirmation (the forget command's reply gives a count only in a DM), and BlobMemoryStore's write rules (`MemoryWriteVisibilityTests`: a public write never matches a private fact while a DM write matches either kind, each kind is capped and evicted on its own, and no write matches or evicts a fact filed elsewhere).
