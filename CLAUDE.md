# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Run Commands

```bash
# Build
dotnet build

# Run
dotnet run --project MonocoBot

# Test
dotnet test

# Publish (release)
dotnet publish MonocoBot --configuration Release --output ./publish
```

## Configuration

Secrets are managed via .NET User Secrets (ID: `monocobot-dev`):
```bash
dotnet user-secrets set "Bot:DiscordToken" "your-token" --project MonocoBot
dotnet user-secrets set "Bot:AiApiKey" "your-key" --project MonocoBot
```

Environment variables use double-underscore prefix: `Bot__DiscordToken`, `Bot__AiProvider`, etc.

Key settings in `BotOptions`:

- **Identity/AI** — Name, DiscordToken, AiProvider (`openai`|`azure`|`ollama`), AiModel, AiApiKey, AiEndpoint, AiTemperature, AiReasoningEffort.
- **Context** — ChannelHistoryWindow (15), MaxChannelHistoryFetch (100), MaxImagesPerRequest (4), MaxImageMegabytes (8).
- **Persistence** — StorageConnectionString, StorageContainerName (`monoco`), MaxMemoriesPerSubject (30).
- **Outbound limits** — MaxOutboundMessagesPerHour (10), MaxScheduledMessagesPerUser (10).
- **Unprompted participation** — AmbientParticipationEnabled (true), AmbientCooldownMinutes (10), AmbientMessagesBeforeSpeaking (4), MaxAmbientRepliesPerHour (20), AmbientDeniedChannelIds (empty). Denied ids must be *parent* channels: participation is keyed on the parent, so a thread's own id in that list does nothing.
- **Other** — HealthPort (8080).

`AiTemperature` and `AiReasoningEffort` are mutually exclusive: reasoning models (gpt-5-mini, o-series) reject `temperature` with a 400, so `ChatOptionsFactory` sends `reasoning_effort` instead and nulls the temperature whenever `AiReasoningEffort` is set. Clear `AiReasoningEffort` to go back to temperature-based sampling on a non-reasoning model.

**Never pass `reasoning_effort` via `ChatOptions.AdditionalProperties` — it is silently dropped.** `Microsoft.Extensions.AI.OpenAI` has no mapping for the key and does not forward unknown additional properties, so the request goes out at the deployment's default effort with no error. The only route that reaches the wire is `ChatOptions.RawRepresentationFactory` supplying an `OpenAI.Chat.ChatCompletionOptions` with `ReasoningEffortLevel` set (an evaluation-only API, hence the narrowly scoped `OPENAI001` suppression). `ReasoningEffortWireTests` pins all of this down by inspecting the actual serialised request body against a fake transport, including that `RawRepresentationFactory` does not clobber the tool definitions. Keep those tests — they are the only thing that catches a silent regression here.

Blob-backed persistence is optional. With `StorageConnectionString` empty the bot still starts, and the memory/scheduling tools report themselves unconfigured rather than throwing at startup (`UnconfiguredMemoryStore`, `UnconfiguredScheduledMessageStore`).

## Architecture

**Discord bot** built on .NET 10, Discord.Net, and Microsoft.Extensions.AI / Microsoft.SemanticKernel with pluggable AI providers.

### Core Flow

`Program.cs` sets up DI and the web host. `DiscordBotService` (IHostedService) connects to Discord, listens for mentions/DMs, and orchestrates the response pipeline by delegating to the services below. Services use interface-based DI — see the **Service lifetimes** rule under Strict Rules for guidance on choosing the correct lifetime when adding new services.

**Conversation history is not stored in-process.** On each mention the bot fetches the last `ChannelHistoryWindow` messages from Discord itself and builds the prompt from those, so context survives restarts and redeploys for free. Discord is the transcript store; Blob storage holds only distilled long-term facts.

### Services (`MonocoBot/Services/`)

- **DiscordBotService** — Main hosted service. Handles Discord events and orchestrates message processing.
- **ChatClientFactory** — Static factory creating `IChatClient` for the configured provider via dictionary dispatch (no `switch`), then wrapped with `UseFunctionInvocation()` for automatic tool invocation.
  Note the built chain is `FunctionInvokingChatClient` → `KernelFunctionInvokingChatClient` → `OpenTelemetryChatClient` → `OpenAIChatClient`: Semantic Kernel's provider registration already contributes a function-invoking layer, so there are **two** stacked. Whether the factory's own call is redundant or load-bearing depends on whether SK's layer invokes `AIFunction`s supplied via `ChatOptions.Tools` rather than only kernel-registered functions — unresolved, so do not remove either layer without testing tool calls end to end.
- **ChatOptionsFactory** (`IChatOptionsFactory`) — Builds per-request `ChatOptions`: tools, plus the mutually exclusive temperature/reasoning-effort handling described under Configuration.
- **ChatUsageReporter** (`IUsageReporter`) — Logs token consumption per reply. Records `InputTokenCount`, `CachedInputTokenCount`, `OutputTokenCount`, `ReasoningTokenCount` and `TotalTokenCount`, plus the requester and channel ids for cost attribution, and a `Trigger` of `Addressed` or `Ambient` so the cost of answering people stays separable from the cost of unprompted participation — the two move independently. An ambient turn is recorded even when the model stayed silent: it was still paid for — the cached and reasoning figures are what answer "is prompt caching working" and "what is reasoning effort costing", the two levers that actually move the bill. Discord ids are pseudonymous personal data, so log retention applies to them; no message or prompt text is logged.
  Values are emitted as structured properties, but **no structured sink is configured** — the app registers only the host defaults, and App Service captures the Console provider's formatted text. The numbers are readable and greppable as-is; querying or summing them needs Application Insights or similar added first (which has its own ingestion cost).
  **Never throws.** `Report` runs after the inference is paid for and before the reply is sent, inside the caller's try/catch, so a failing log sink would otherwise cost the user an answer they were billed for. It swallows everything.
  **Logs counts, never prices.** Rates change and vary by region, so a hardcoded price would quietly produce confident wrong figures.
  **Nullable counts are not coerced to zero.** A null means the provider did not report that detail, which is not the same as reporting none — flattening them would make "caching is off" indistinguishable from "caching was never measured".
  Usage is **summed across tool round-trips** by the function-invoking client, not by this reporter, which reads `response.Usage` verbatim. A tool call resends the whole prompt, so one logged line already covers total consumption for that reply rather than just the final call. `UsageAggregationTests` verifies the summing against a scripted transport and separately asserts production's chain contains a function-invoking client.
  Reading hazard: when only some calls in a multi-round-trip reply report cached-token detail, the aggregate mixes scopes, so a `cached / input` ratio is only trustworthy if every call reported. Azure includes the detail on every call in practice.
- **SystemPromptProvider** (`ISystemPromptProvider`) — Loads and caches the system prompt from `Resources/system-prompt.txt`, replacing `{BotName}` with the configured bot name.
- **ConversationBuilder** (`IConversationBuilder`) — Assembles the prompt: a stable system message, then a volatile "live context" system message (current time, who is speaking, whether the setting is public, the roster, remembered facts), then channel history. **The split is deliberate** — keeping the large prompt byte-identical between calls keeps it eligible for prompt caching, so don't fold live context back into the main system message.
  Two entry points, `BuildAddressedAsync` and `BuildAmbientAsync`, rather than one method with a flag. Only the ambient prompt mentions the silence sentinel: offering it on an addressed turn would licence the model to ignore someone who asked a question.
  **The roster is the only place mention syntax is given to the model.** Transcript lines carry `[Name at <timestamp>]:` and no `<@id>` — the prefix used to include one, which is part of how the annotation leak got imitated. `ConversationContextTests` pins that the transcript stays free of mention syntax.
  **The roster is not everyone, and the prompt no longer claims it is.** It holds the requester, the authors in the fetched window, and whoever those messages mentioned — so anyone who has not spoken lately is absent, and the model has no mention text for them. It once read "the live context lists everyone present", which told the model the roster was exhaustive and left `FindUser` unreachable in practice: asked to challenge someone who had not spoken, it wrote the bare name and summoned nobody. Widening the roster to the whole guild was rejected (uncacheable prompt that scales with membership); the prompt now says the roster covers recent speakers only and requires a directory lookup before summoning anyone absent. **That is a prompt fix, so it is a nudge rather than a guarantee** — verify it in a real server, especially at `AiReasoningEffort: low`, where tool-call discipline is weakest.
  **Image attachments are carried as content, not as filenames.** `ToChatMessage` asks `IAttachmentImageLoader` which attachments were actually fetched: those ride along as `DataContent` parts, and everything else is named in the text as `[attached, which you cannot see: x]`. Before this, every attachment was a bare `[attached: x.png]` and nothing more, so the bot was handed a filename, took it for a picture it ought to describe, and correctly answered that it could not see attachments. The distinction is the point — a file that failed to load must never read the same as one the model is looking at. Self turns are text-only: the assistant role cannot carry image parts, and the provider rejects them.
- **DiscordChannelHistoryProvider** (`IChannelHistoryProvider`) — Fetches and normalises recent channel messages (ordered by snowflake `Id`, not timestamp), mapping the bot's own messages to `ChatRole.Assistant`. Owns the single `Describe` mapping so callers never re-implement mention stripping, and collects the mentioned users each message refers to so the builder can assemble its roster.
  **Attachments are carried as `ChannelAttachment` data, never described in `Content`.** Only the consumer knows what it can do with a file — the conversation builder can show the model an image it fetched, while `ReadChannelHistory` answers in text and can never show one. Baking `[attached: x]` into the content forced one wording on both, and the wrong one tells the model it cannot see a picture it is looking at.
  **Display names resolve through the guild first.** `DiscordSocketClient.GetUser` returns a `SocketGlobalUser`, never a `SocketGuildUser`, so resolving only that way reports the raw username — which made the same person read as "Venom" in the author prefix and "venom2409" inside the text of the same message.
- **AttachmentImageLoader** (`IAttachmentImageLoader`) — Downloads the image attachments in a window so they can be put in front of the model as pictures. Newest first, capped at `MaxImagesPerRequest`, skipping anything over `MaxImageMegabytes`; an attachment absent from the result is one the model cannot see.
  **The bytes are fetched here rather than handing the provider Discord's CDN URL.** Three reasons, and the first is the load-bearing one: a failed fetch degrades to an unseen attachment, where `UriContent` would make the provider answer 400 and cost the user the whole reply. It also keeps a local provider from needing the public internet, and makes the expiry window on Discord's signed URLs irrelevant.
  **Never throws.** Each fetch is isolated, so one dead attachment does not cost the others, and no attachment costs the reply.
  **The media type is normalised, not passed through.** Discord's reported content type is trusted first and the filename extension is the fallback, but either way the answer must be one of png/jpeg/gif/webp. An `image/bmp` refused here would otherwise be refused by the provider mid-reply.
  Images are capped because one costs roughly as much as the entire text prompt. `ChatUsageReporter` is what shows whether that is biting, and it separates Addressed from Ambient — note that ambient turns pay for images too, including the ones where the model then stays silent.
- **MessageContextAccessor** (`IMessageContextAccessor`) — `AsyncLocal`-backed ambient `MessageContext` (requester, channel, guild) that flows into tool invocations. Tools read the requester from here rather than from an AI-supplied parameter, so prompt injection cannot spoof who is asking.
- **MessageContentProcessor** (`IMessageContentProcessor`) — Strips bot mentions, resolves user mentions to display names, and extracts author display names.
  **Rewrites `<@id>` to a bare `@DisplayName` and adds nothing alongside it.** The bot's own replies are replayed to it as assistant turns, so anything added here is shown to the model in its own voice and comes back imitated: an earlier annotation of the form `@Name (Discord mention: <@id>)` appeared verbatim in its answers. Mention syntax reaches the model through the live-context roster and nowhere else.
- **BotAddressDetector** (`IBotAddressDetector`) — Answers whether a message was aimed at the bot: an @mention, a DM, a reply to something it said, or its configured name spoken plainly. Takes `IUserMessage` rather than `IMessage`, because `ReferencedMessage` lives there.
  **A reply counts however the ping toggle was set.** Discord only adds the replied-to author to `MentionedUserIds` when the sender left the toggle alone, but that toggle chooses whether a notification is sent, not who is being spoken to. With it off, a direct reply to the bot fell through to the ambient gate, where the message threshold usually swallowed it. That Discord inlines `referenced_message` on MESSAGE_CREATE is reasoned from the API, not verified — confirm with a real ping-off reply. The name match uses explicit lookarounds rather than `\b`, because a configured name may begin or end with a non-word character.
  **The message is reduced to the parts that are speech before the name is looked for.** Fenced blocks go first, then each token is trimmed of wrapping decoration (`_ * ~ " ' ( ) [ ] { } ! ? , ; .`) and dropped if it is `<…>` markup, a `:shortcode:`, or contains a backtick, a leading slash or backslash, an internal colon, an embedded `@`, an underscore *between* word characters, a dot between word characters, or a slash alongside a dot. Matching raw text made a CI link, a log path, `MONOCO_API_KEY`, `monoco:latest` and a custom emoji each read as addressed — a full-tool reply that skips the gate. Trimming decoration first is what keeps `_Monoco_`, `**Monoco**` and `<:monoco:12345>!` correct; an ends-with test alone was defeated by one trailing character. `Hey Monoco.`, `Monoco: what's the weather`, `Monoco-style`, `Monoco/Esquie` and `well...Monoco` all still reach it.
  Both the underscore and slash rules are deliberately narrow. Rejecting *any* underscore threw away `_Monoco_: what now`, because trimming only strips the extreme ends and one trailing character leaves the emphasis marker in place; and testing the slash rule for a colon cost `Monoco/Esquie: who wins` while catching no URL, since an interior colon is already refused earlier.
  **Known misses, accepted:** a full stop with no space after it (`Monoco.what`) and an interior colon (`Monoco:D`) read as a hostname and a tag. Every rule tried for them reintroduced worse false positives.
  **Known false positives, accepted:** an *unfenced* paste — a log line, JSON, a diff — that merely contains the name reads as speech, because it is speech-shaped. Only a fence protects it. That is inherent to "name spoken plainly means addressed", which is the behaviour that was asked for.
  **A configured name the stripper would itself remove disables name matching and warns** — `Monoco_Bot`, `Monoco.ai`. Silently never matching is the same failure the blank-name guard exists to prevent.
  **A blank `Bot:Name` disables name matching and logs a warning.** `Regex.Escape("")` is `""`, leaving a pattern of nothing but lookarounds that matches the empty string between almost any two characters — unguarded, `"ok."` and `"hey, you"` both read as addressed. Unreachable by name is the safe failure; reachable by everything is not.
- **AmbientParticipationGate** (`IAmbientParticipationGate`) — The cheap in-process decision about whether an unprompted turn is worth paying for; nothing in it calls the model. See **Unprompted participation** below.
- **SilenceDetector** — Static utility reading the one answer an unprompted turn may give instead of speaking. The sentinel must be the whole trimmed answer; a reply that merely *contains* it is still sent, so a leak shows up as a visible oddity rather than silently swallowing a real remark.
- **SlidingWindow** — Permits per rolling window, used for the global ambient ceiling. A limit of `0` disables the activity and refuses without inspecting the window. `Refund` hands back the most recent permit, for an action authorised that then did not happen.
- **ParticipationChannel** — Static utility collapsing a thread onto its parent channel id. A thread carries its own id, so without this the denylist — the only off switch ambient mode has — silently fails to cover threads, and each thread earns its own quiet period. Only `SocketThreadChannel` exposes a parent (`IThreadChannel` has no such member in Discord.Net 3.19 and cannot be substituted), so that branch is reasoned from the API, not covered by a test. Verify against a real thread.
- **GroupMentionDetector** — Static utility spotting `@everyone`, `@here` and role pings so suppression can be reported rather than silent. The lookbehind keeps `<@123>` (a user mention) and `name@everyone.com` from matching; only `<@&123>` counts as a role ping.
- **MessageSplitter** — Static utility that splits messages exceeding Discord's 2000-char limit on newline boundaries.
- **DiscordMessageSender** (`IMessageSender`) — Sends AI responses back to Discord, splitting as needed.
- **DiscordGateway** (`IDiscordGateway`) — The narrow slice of Discord the outbound path needs (current user id, connection state, resolve user, resolve message channel), each falling back to REST when the socket cache misses. Exists so the guardrail chokepoint can be tested.
- **DiscordGuildDirectory** (`IGuildDirectory`) — Synchronous reads of the guild cache, returned as Discord's *interfaces* (`IGuildUser`, `IGuildChannel`) rather than its socket types. Exists so the two resolvers below can be substituted and tested; taking `DiscordSocketClient` directly is what previously left `DiscordUserResolver` with no coverage at all. Keep it synchronous — `SocketGuild.Users`/`.Channels`/`.GetUser` are all sync, so nothing here needs `await`, and making it async would turn `IUserResolver`'s authorisation calls async all the way into the outbound chokepoint for no behavioural gain.
  **The requester-membership predicate itself is still untestable.** `SharedGuilds` filtering `_discord.Guilds` is what makes guardrail 4 true, and it lives inside the adapter, so dropping the filter — which would let the bot DM anyone the *bot* shares a guild with, in a requester's name — passes the whole suite. Not a regression; the predicate was equally untestable before. Moving it to the resolvers would fix that and is the thing to do if this seam is touched again.
  **Known limitation: this reads the cache only, while the send path falls back to REST.** `SocketGuild.GetUser` returns null for an uncached member, whereas `DiscordOutboundMessenger.ValidateGuildChannelAsync` uses `IGuild.GetUserAsync`. `AlwaysDownloadUsers = true` fills the member cache asynchronously after GUILD_CREATE, so on a cold start or in a large guild `FindChannel` can answer "no channel stands open to you" about a channel the send path would have accepted — a permission conclusion drawn from a cache miss. Pre-existing for `FindUser`, new for `FindChannel`. Reasoned from the Discord.Net API, not verified; check it against a cold start before trusting either way.
  `FindChannel` also checks only the *requester's* permissions, not the bot's, so it can offer a channel that `SendChannelMessage` then refuses with "I have no voice in #X".
- **DiscordUserResolver** (`IUserResolver`) — Ranked name lookup across guilds the requester shares with the bot, excluding bots and de-duplicated by user id; also answers `SharesGuildWith`.
- **DiscordChannelResolver** (`IChannelResolver`) — Ranked channel lookup by channel name, server name, or both, across guilds the requester belongs to.
  **Filters by the requester's permissions at discovery, not only at send.** `DiscordOutboundMessenger` already refuses a channel the requester cannot view and send in, but a channel *name* is itself disclosure: a private `#moderators` must not surface through a lookup merely because posting to it would be refused later. Two-sided enforcement, the same shape as the DM-privacy invariant.
  **Names are normalised to letters and digits, lowercased, on both sides.** Discord channel names are hyphenated and lowercase while people type them as words, so comparing raw text misses the ordinary phrasing — `side quest` would not find `#side-quest`, which is the exact query that motivated the tool. A leading `#` and leading emoji fall away for free.
  **Plain text channels only.** `SocketThreadChannel`, `SocketVoiceChannel` and `SocketNewsChannel` all derive from `SocketTextChannel`, so an unfiltered sweep buries the channel someone meant under every live thread in the server. The filter tests Discord's *interfaces* (`is ITextChannel and not IThreadChannel …`) precisely so it lives in the testable resolver rather than the untestable adapter.
  **An empty result never states why.** `ChannelSearchResult` distinguishes "could not match that name" from "found nothing", because the resolver knows the first before it looks at any channel and reporting it as a permission conclusion would be a claim it never reached. It deliberately does *not* separate "no such channel" from "closed to them": saying which would confirm a hidden channel exists. The tool says it cannot tell the two apart, so the model does not invent a reason — which matters more now that the prompt tells it to report what it is told.
  **A name that normalises away to nothing is not the same as no name at all.** Absence widens the search — an unsupplied channel name matches every channel, an unsupplied server name every guild — so conflating the two turned an emoji-only server name (routine on Discord) into a list of every channel in every shared guild, reported under the name that was actually asked for. The resolver decides "supplied" on the raw string and "matchable" after normalising, and refuses when something supplied cannot match.
  Capped at 25 matches, and `ChannelSearchResult.WasTruncated` is carried rather than inferred: a list cut short without saying so is how the model comes to state that a channel does not exist.
  `ResolvedChannel.IsSystemChannel` reports Discord's system channel as exactly that — where welcome messages go. Discord has had no "default channel" since 2017, and labelling it one invited posting into `#welcome`.
- **DiscordOutboundMessenger** (`IOutboundMessenger`) — The only path for proactive sends *and* for scheduling them. Enforces all four guardrails (see below) on both. Depends on `IDiscordGateway` rather than `DiscordSocketClient` so delivery is testable; keep it that way, since taking the concrete client is what previously left `DeliverAsync` with no behavioural coverage at all.
- **SlidingWindowRateLimiter** (`IOutboundRateLimiter`) — Per-user hourly cap on proactive sends, with `Refund` for actions refused after authorisation. A limit of `0` disables sending and must refuse rather than inspect an empty window. The per-user entry list is deliberately never removed from the dictionary: locking on it is only safe because `GetOrAdd` always returns the same instance.
- **BlobMemoryStore** / **BlobScheduledMessageStore** (`IMemoryStore`, `IScheduledMessageStore`) — Blob-backed persistence built on `BlobJsonDocumentStore<T>`.
- **BlobJsonDocumentStore\<T\>** (`IJsonDocumentStore<T>`) — Shared read-modify-write helper using ETag optimistic concurrency (`IfMatch`, or `IfNoneMatch: *` to create), retrying on 409/412, with an in-process semaphore to avoid self-conflict.
  **`MutateAsync` may invoke its callback more than once.** A lost write is retried against freshly loaded content, so a callback must reset any state it captures *at entry* — otherwise an abandoned attempt's outcome is reported as though it was committed. This caused two real bugs: a reminder reported as scheduled that did not exist, and an announced eviction that never happened. `BlobStoreRetryTests` pins both via a fake that replays the callback.
- **ScheduledMessageDispatcher** — `BackgroundService` polling every 30s. **Claims due messages before delivering them**, so a crash mid-flight loses a reminder rather than sending duplicates — which is also why every delivery failure must be logged. Does not claim until the gateway is `Connected`.
- **AiToolRegistry** (`IAiToolRegistry`) — Centralizes AI tool registration. Creates `AIFunction` wrappers via `AIFunctionFactory` and exposes two sets: `GetTools()` for addressed turns and `GetAmbientTools()` for unprompted ones. The ambient set is derived by **reference** equality against the withheld instances, not by name, so renaming a tool cannot quietly slip it back in. Test the split through `ChatOptionsFactory`, not just here — see **Unprompted participation**.

### Unprompted participation

The bot answers three kinds of message, decided in `DiscordBotService.OnMessageReceivedAsync`:

- **Addressed** — an @mention, a DM, or its name spoken plainly (`IBotAddressDetector`). Always answered, full tool set, reply threaded to the triggering message, no cooldown.
- **Ambient** — nobody addressed it. `IAmbientParticipationGate` decides in-process whether to pay for an opinion at all; the model may then decline.
- Everything else is still counted as channel activity, which is what eventually opens the gate.

The gate is the only bound on unprompted replies, because ambient mode is **on everywhere by default** and limited by a denylist rather than an allowlist. It requires all of: the feature enabled, the channel not denied, `AmbientMessagesBeforeSpeaking` messages since the bot last spoke or last considered speaking, `AmbientCooldownMinutes` elapsed, and a permit from a single hourly ceiling shared across every channel and server.

- **The hourly permit is spent when the gate opens, not when a message is sent.** The cost being bounded is the inference; a turn the model declines was still paid for. The cheap per-channel rules are checked *first* so a refusal by them never spends a permit — otherwise quiet channels would drain the budget before a busy one reached its threshold. `AmbientParticipationGateTests` pins that ordering.
- **A turn that never returned a response refunds its permit; one that did does not.** `DiscordBotService` tracks this with an `inferenceCompleted` flag set after `GetResponseAsync` returns, and calls `RefundPermit` only from the failing branch. Note what the flag actually measures: a reply can span several billed calls through the function-invoking client, so a failure in a later tool round-trip still refunds even though the first call was paid for. Accepted — the alternative withholds the refund from a total outage, which is the case the refund exists for. Without it a ten-minute provider outage spends every permit on calls that produced nothing and leaves the bot mute for the rest of the hour — the same reasoning as `SlidingWindowRateLimiter.Refund`. The quiet period is deliberately *not* rolled back, so a channel whose turns keep failing does not retry on every message.
- **Participation is keyed on the parent channel, via `ParticipationChannel.IdOf`.** See above: threads would otherwise escape the denylist.
- **`NoteSpoke` for an addressed turn is called once in `OnMessageReceivedAsync`, not in the paths that send.** All three of those paths speak, including the error notice posted when a reply fails, and leaving it to them meant a failed reply never restarted the quiet period — so the bot could apologise and then interject unprompted on the very next message.
- **Considering counts as speaking for cooldown purposes.** Both `TryOpen` and `NoteSpoke` restart the quiet period and reset the counter. Were a declined turn to leave the counter alone, every subsequent message in that channel would re-evaluate and burn the hourly budget in seconds.
- **An addressed reply resets the counter, so the bot is silent for `AmbientMessagesBeforeSpeaking` messages after every conversation.** Working as designed, and worth knowing before it is reported as a bug: in a quiet two- or three-person server, four messages can take hours, so inviting something ("show me your favourite") and then ignoring it is the expected shape. The dial is a runtime setting (`Bot__AmbientMessagesBeforeSpeaking`), so tune it in App Service rather than in code. The targeted fix for the common case is elsewhere — a reply to the bot is now an addressed turn and skips the gate entirely.
- Gate state is in memory by design. A restart forgets the quiet periods, which at worst lets the bot speak once sooner.
- Entries in the per-channel dictionary are deliberately never removed: locking on them is only safe because `GetOrAdd` always returns the same instance.
- **The bot does not write anything to memory on an unprompted turn.** `Remember` is withheld from the ambient tool set *and* refuses on its own when `MessageContext.IsUnprompted`, the same two-sided enforcement the DM-privacy invariant uses: the rule has to hold without depending on which tool set a caller passed.
  Passive learning was built and then taken back out, so do not restore it without reading this. A fact nobody asked to be kept has no owner. Filing it under the triggering speaker — whoever merely spoke last — puts one person's claim about another in the subject's memory and records them as having requested it. Filing it in Guild scope instead is worse: `ConversationBuilder.LoadMemoriesAsync` injects **every** guild entry whenever `GuildId is not null`, with no regard for which channel it came from, so anything overheard in a channel missing from the denylist becomes readable from every other channel — automatically, with nobody choosing to share it. `RecallUserAsync` also reads User scope only, so the bot would answer "nothing is remembered about Duke" while that same reply's live context already held the fact.
  The DM-privacy invariant does not cover any of this: what widens here is cross-channel exposure *within* a guild, which that invariant never addressed.
- **`FindChannel` is withheld from ambient turns for a different reason than the rest**, and enforced on both sides like `Remember`. It acts in nobody's name, but it lists channels filtered by the permissions of whoever merely spoke last, so an unprompted turn invites naming a channel aloud that others present cannot see. `AiToolRegistry` withholds it *and* the tool refuses on `context.IsUnprompted`, because the rule must hold without depending on which tool set a caller passed — and `DiscordBotService`'s choice of `CreateAmbient()` is itself unpinned.
  Note it does not have the send tool's excuse: `FindChannel` returns `<#id>` links, which can be written straight into a reply with no send tool at all. **Accepted residue:** the same disclosure is possible on an *addressed* turn in a public channel, since the filter proves only that the requester may see the channel, not the audience. Tolerated because the requester could paste the link themselves.
- **Ambient turns withhold `SendDirectMessage`, `SendChannelMessage`, `ScheduleMessage`, `Remember`, `Forget` and `FindChannel`.** Every one of those acts in a person's name — the outbound guardrails attribute a send to whoever happened to speak last and spend *their* hourly budget, `Forget` destroys memories, and `Remember` keeps something nobody agreed to have kept. On a turn nobody asked for, that person asked for nothing.
  `AmbientToolRestrictionTests` guards the split **at the `ChatOptionsFactory`**, not only at the registry. Asserting on the registry alone left the restriction unenforced: pointing `CreateAmbient` at `GetTools` passed the entire suite, so an unprompted turn could silently regain every one of those tools. `ReasoningEffortWireTests` stubs the two sets with *different* functions for the same reason — identical stubs cannot tell them apart.
- An ambient failure says nothing to the channel. Nobody asked for an answer, so an error notice would be the bot interrupting a conversation to complain; the log is the right place. There is no typing indicator either, since silence is the common outcome and typing before saying nothing is a tell.
- The model declines by answering with exactly `Constants.SilenceSentinel`. An empty answer counts as silence too — nothing is owed on a turn nobody asked for.

### Proactive messaging guardrails

`DiscordOutboundMessenger` is the chokepoint, deliberately: guardrails live in the service rather than in prompt instructions, so the model cannot be talked out of them.

1. **Attribution** — every outbound message gets a `-#` subtext footer naming the requester. Non-optional.
2. **No permission escalation** — posting to a channel is refused unless the *requester* can themselves view and send there.
3. **Rate limiting** — per-requester hourly cap.
4. **Shared guild required** — DMs only to users who share a server with the requester, and never to bots. `DiscordUserResolver.FindCandidates` excludes bots so this cannot be sidestepped through name resolution.
5. **User pings only** — every send of model-authored text passes `AllowedMentions` permitting `Users`, so `@everyone`, `@here` and role pings are suppressed. Those are governed by the *bot's* MentionEveryone permission, not the requester's, so the Discord default let someone who may speak in a channel but may not ping everyone have the bot do it for them — guardrail 2 inverted.
   Enforced in two places, because there are two ways out: the four proactive sends in `DiscordOutboundMessenger` (`SendDirectMessageAsync`, `SendChannelMessageAsync`, and both branches of `DeliverAsync`), and the ordinary reply path in `DiscordMessageSender`. The reply path is the *easier* route — "Monoco, say @everyone assemble" needs no tool at all — so fixing only the outbound half left the guardrail claiming more than it did.
   **`DiscordMessageSender` sets `MentionRepliedUser = true` explicitly.** Supplying allowed mentions at all changes the default for it, so adding the restriction without this silently stops a threaded reply notifying the person it answers. That it is Discord-side default behaviour rather than anything in this codebase makes it worth confirming in the app.
   **Suppression is reported, never silent.** `GroupMentionDetector.SuppressionNotice` appends a line to the outbound tool results when a message named `@everyone`, `@here` or a role, and the prompt states the rule for the reply path, which has no tool result to carry one. Without this the bot writes the ping, is told "Proclaimed in #general", and reports a summons that notified nobody — the same failure `MemoryWriteResult.Stored` and the search-failed-versus-no-results distinction exist to prevent.
   **The restriction is stricter than Discord**, deliberately: a role flagged mentionable can be pinged by any member, so suppressing role pings removes something the requester holds themselves. That is a policy choice rather than guardrail 2's reasoning, which applies only to `@everyone`/`@here`.
   `OutboundMentionTests` and `MessageSenderMentionTests` find the `AllowedMentions` argument by type rather than position, since Discord.Net's parameter list is long and keeps growing. The four sends in `DiscordBotService` are fixed strings and need nothing.

**Scheduling goes through the same chokepoint and obeys the same rules.** `IOutboundMessenger.ScheduleAsync` owns scheduling precisely so the guardrails cannot be skipped:

- The rate limiter is consumed **when the errand is accepted**, not when it is delivered. `MaxScheduledMessagesPerUser` caps queue depth only; on its own it is not a rate limit, because delivery frees a slot — ten reminders due in 31 seconds would otherwise loop forever at roughly ten sends per minute.
- `DeliverAsync` **re-checks authorisation at delivery**, since it may have been established up to a year earlier. A requester who lost their role, left, or was banned no longer gets posts sent in their name. The check branches on `IGuildChannel`, **not** `SocketGuildChannel` — a channel resolved over REST is a `RestTextChannel`, which is not a socket guild channel and would skip the check entirely.
- Channel resolution yields `IMessageChannel`, **not** `SocketTextChannel`. `SocketDMChannel` is not a `SocketTextChannel`, so narrowing that type silently discards every reminder scheduled inside a DM. `OutboundSchedulingTests` covers this behaviourally, through `IDiscordGateway`.
- `ScheduleAsync` is the only path that turns a model-supplied *name* into a recipient, so an ambiguous name is refused rather than resolved to whoever sorted first. `SendDirectMessage` takes an explicit user id and `FindUser` returns all candidates for disambiguation.
- The rate limiter is **refunded** when the action is refused after authorisation (queue full, or the store throwing). Without that, a refusal costs budget for something that never happened — and because the model retries after a refusal, it compounds.
- Delivery failures are logged. Because `ClaimDueAsync` deletes before delivering, an unlogged failure is untraceable data loss. `ScheduledMessageDispatcher` also refuses to claim until the gateway reports `Connected`, so a restart with overdue errands does not drain the queue against an empty channel cache.

### AI Tool System (`MonocoBot/Tools/`)

Tool classes are registered in DI and wrapped by `AiToolRegistry`. Methods use `[Description]` attributes for AI discovery. The function-invoking middleware in the chat client chain handles automatic tool invocation.

**Monoco is not a service, and the prompt says so explicitly.** No capability lists, no menus of what someone might ask for, no closing offers of assistance. He had been answering idle questions by enumerating three things he could do and asking "What would you have me do?" — nothing had forbidden it. The same section forbids writing mention syntax into prose as an aside, which is the prompt-side half of the annotation-leak fix.

**Do not list tools in `system-prompt.txt`.** Names and descriptions already reach the model through `ChatOptions.Tools`; duplicating them in the prompt previously drifted out of sync and advertised three Steam tools that did not exist. The prompt carries usage *policy* only.

Available tools:
- **WebSearchTools** — `SearchWeb` (DuckDuckGo HTML scraping, no API key), `ReadWebPage` (HTML fetch + cleanup, 4000-char limit).
  Scraping means the layout can change under us, so **a failed scrape must never read as an empty result set**: a missing results container returns an explicit "search is not working" message telling the model not to guess, while DuckDuckGo's own `no-results` block returns a genuine "no results found". Conflating the two is what made a silently broken tool look like an empty internet. A keyed search API was tried and rejected — Brave now requires a card on file and caps the free credit at roughly 1,000 searches a month, which is not worth it here.
- **SteamTools** — `LookupSteamPrice` (Steam Store API). Passes a country code so Steam returns real regional pricing. **Never FX-convert a Steam price.** Regional prices are set independently, so converting by exchange rate invents a figure Steam would never charge. When Steam answers in a different currency than was requested — which happens because `CurrencyHelper.GetSteamCountryCode` falls back to `za` for unmapped currencies — report Steam's own currency and say so. `CurrencyHelper` deliberately has no exchange-rate helper; do not add one back.
- **DateTimeTools** — `ConvertTimezone`. There is deliberately no "what time is it" tool; the current time is injected into the live context instead, because cheap models forget to call it.
- **WeatherTools** — `GetCurrentWeather`, `GetWeatherForecast` (Open-Meteo API, 1–7 day forecasts).
- **ConversationTools** — `ReadChannelHistory`, for reaching further back than the injected window. Renders attachments itself, as `[attached: x — files this reading cannot show you]`: the tool answers in text and can never carry an image, and a filename listed without that caveat is how a file comes to be taken for one that was looked at.
- **MemoryTools** — `Remember`, `Recall`, `Forget`. Reads the requester from the ambient context, never from a model-supplied argument. `Remember` refuses outright on an unprompted turn — see **Unprompted participation** for why passive learning was removed rather than rescoped.
- **DirectoryTools** — `FindUser` (name → user ID and mention syntax), `FindChannel` (channel and/or server name → channel ID). `FindChannel` is what makes `SendChannelMessage` reachable at all: it takes a raw channel id, and before this there was no tool anywhere that turned a name into one, so "post in the side quest server" was unanswerable from a DM — the capability was wired end to end but unaddressable.
- **MessengerTools** — `SendDirectMessage`, `SendChannelMessage`, `ScheduleMessage`. A thin facade: every guardrail lives in `DiscordOutboundMessenger`. `ScheduleMessage` parses timestamps with `InvariantCulture` + `AssumeUniversal | AdjustToUniversal` — the default parse honours host culture and timezone, which silently shifted bare timestamps by the server's offset and swapped day/month between machines.
- **CurrencyHelper** — Static utility for price formatting and Steam country codes only.

### Memory model

Two scopes, and one invariant worth protecting:

- **User scope** — facts about a person, which follow them across channels.
- **Guild scope** — facts shared server-wide.
- **Invariant: facts learned in a DM are stored with `IsPrivate: true` and never surface in a public channel.** This is enforced in two independent places, and both must stay:
  - *Write side* — `MemoryTools.Remember` sets `IsPrivate: !storeToGuild && context.IsDirectMessage`, so a private fact can only ever land in User scope.
  - *Read side* — `ConversationBuilder.LoadMemoriesAsync` applies one visibility rule across **every** scope, and `MemoryTools` filters `IsPrivate` on the user, guild, and delete paths. Do not special-case guild scope as "always public" and skip the filter; the read-side check must hold on its own, without relying on how the data got there.
  - *Delete side* — `Forget` only matches private entries inside a DM. In a public channel the reported count would itself confirm that a privately-told fact exists.
- `Recall` on another user hard-codes `includePrivate: false` and never returns their private facts.

`MemoryVisibilityTests` guards this by feeding the read path a private *guild-scope* entry that the write path would never produce. Keep it — it is what distinguishes an enforced invariant from an accidental one.

Oldest facts are evicted per subject past `MaxMemoriesPerSubject`. `MemoryWriteResult.Stored` is `false` when a duplicate fact was rejected; report that honestly rather than claiming it was saved.

### Models (`MonocoBot/Models/`)

- `MessageContext.cs`, `ChannelMessage.cs`, `ChannelAttachment.cs`, `ChannelParticipant.cs`, `LoadedImage.cs`, `ResolvedUser.cs`, `ScheduledMessage.cs`, `ReplyTrigger.cs` — internal domain records. `MessageContext.IsUnprompted` marks a turn nobody asked for; tools read it to avoid acting in the name of whoever merely spoke last.
- `Memory/` — `MemoryEntry`, `MemoryScope`, `MemoryDocument`, `MemoryWriteResult`.
- `Steam/SteamModels.cs` — Steam Store API response types.
- `Weather/WeatherModels.cs` — Open-Meteo geocoding and weather response types.

### Constants & Resources

- `Constants.cs` — `DiscordMaxMessageLength` (2000), `BotUserAgent`, `BrowserUserAgent`, `SilenceSentinel` (`[silence]`).
- `Resources/system-prompt.txt` — Monoco's personality prompt. Copied to output directory at build time.

## Testing

`MonocoBot.Tests/` — xUnit tests with NSubstitute for mocks and Flurl.Http test fixtures for HTTP mocking.

Covers: MessageSplitter, MessageContentProcessor, SystemPromptProvider, SlidingWindowRateLimiter (including refund and zero-limit), MemoryTools and ConversationBuilder (scoping and the DM-privacy invariant), DiscordOutboundMessenger (scheduling guardrails and delivery-time re-authorisation), BlobMemoryStore/BlobScheduledMessageStore (mutation-retry correctness), MessengerTools (invariant timestamp parsing), ChatOptionsFactory (reasoning-effort wire format), ChatUsageReporter (token logging), usage aggregation across round-trips, BotAddressDetector (name matching and its false positives), DiscordChannelResolver (permission filtering, normalised matching, server scoping, channel-type exclusion, truncation), DiscordUserResolver (bot exclusion, ranking, de-duplication), mention suppression on both the outbound and reply paths (including that a reply still pings whoever it answers, and that suppression is reported back), GroupMentionDetector, DirectoryTools (its own guards, which the resolver's tests cannot reach), AmbientParticipationGate (threshold, denylist, shared ceiling, budget ordering), SilenceDetector, AttachmentImageLoader (type filtering, size and count caps, newest-first, failure isolation), conversation attachments (image content placement, the unseen marker, text-only self turns), AmbientToolRestriction (which tools an unprompted turn may reach), ConversationContext (roster and transcript hygiene), DateTimeTools, CurrencyHelper, SteamTools, WeatherTools, WebSearchTools.

`DiscordBotService`, `ConversationTools` and `DiscordChannelHistoryProvider` take the concrete `DiscordSocketClient`, so they have no behavioural coverage. The resolvers no longer do — they read the guild cache through `IGuildDirectory`, which is the pattern to follow for anything new that needs it. For `DiscordBotService`, the decisions it makes were pushed into `IBotAddressDetector`, `IAmbientParticipationGate`, `SilenceDetector` and `ParticipationChannel` precisely so they could be tested without it. Keep new decisions out of that class for the same reason — and note what still lives there and is therefore unpinned: which tool set is passed (`Create()` vs `CreateAmbient()`), the DM exclusion on the ambient path, the no-reply-reference choice, and when the permit is refunded. Nothing would fail if the ambient path quietly started passing the full tool set. Taking `IDiscordGateway` instead of the concrete client, as `DiscordOutboundMessenger` already does for this reason, would make those assertable.

`Support/ScriptedChatTransport` is the shared fake HTTP transport for the OpenAI client: it captures outgoing request bodies and replies with scripted completions, so the real Microsoft.Extensions.AI mapping and the function-invocation middleware run without a live endpoint. Build its JSON fixtures with the serializer rather than interpolated raw strings — brace escaping there is easy to get subtly wrong and fails confusingly. `Support/RecordingLogger` captures log entries with their structured state so tests assert on individual property values, not formatted strings. `Support/StubImageLoader` states outright which attachments the model got to look at, so the builder's attachment behaviour is testable without HTTP.

When adding a test, check it can actually fail: a guard that only asserts framework type relationships, or that compares two values derived from the same unchanged source, passes just as happily against the bug it was written for.

## Deployment

Deployed to Azure Web App ("Monoco-discord-bot") via GitHub Actions (`.github/workflows/main_monoco-discord-bot.yml`). Builds on ubuntu-latest with .NET 10.x, deploys via Azure OIDC.

App Service **"Always On" is required** — both for the Discord gateway connection and for `ScheduledMessageDispatcher` to keep polling for due reminders.


## Code Conventions

- **Separation of abstractions and implementations:** Interfaces and base classes must never share a file with concrete implementations. Place them in separate folders — `Abstract/` for interfaces and base classes, `Concrete/` for implementations. For example: `Services/Abstract/IMessageSender.cs` and `Services/Concrete/DiscordMessageSender.cs`.

- **Vertical spacing:** Separate logically distinct lines or blocks with a blank line to aid readability. For example, always follow a variable declaration with a blank line before the next logical statement.

## Strict Rules

- **Service lifetimes:** Do not default to `.AddSingleton` when registering new classes. Evaluate the appropriate lifetime (`Singleton`, `Scoped`, or `Transient`) on a case-by-case basis.

  In this application, all current services are correctly registered as Singletons. The root of the DI graph is `DiscordBotService` (a hosted service, which the runtime registers as Singleton). Any service injected into a Singleton must itself be Singleton to avoid captive dependencies — a shorter-lived instance held permanently inside a longer-lived one. Additionally, this is a Discord bot with no HTTP request scope, so `Scoped` has no natural boundary here. The rule still applies when adding new services: if a service is not a dependency of an existing Singleton and has no shared state, prefer `Transient`.

- **Comments:** Do not add comments unless they explain something that cannot be made clear through the code itself.