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
- **Context** — ChannelHistoryWindow (15), MaxChannelHistoryFetch (100).
- **Persistence** — StorageConnectionString, StorageContainerName (`monoco`), MaxMemoriesPerSubject (30).
- **Outbound limits** — MaxOutboundMessagesPerHour (10), MaxScheduledMessagesPerUser (10).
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
- **ChatUsageReporter** (`IUsageReporter`) — Logs token consumption per reply. Records `InputTokenCount`, `CachedInputTokenCount`, `OutputTokenCount`, `ReasoningTokenCount` and `TotalTokenCount`, plus the requester and channel ids for cost attribution — the cached and reasoning figures are what answer "is prompt caching working" and "what is reasoning effort costing", the two levers that actually move the bill. Discord ids are pseudonymous personal data, so log retention applies to them; no message or prompt text is logged.
  Values are emitted as structured properties, but **no structured sink is configured** — the app registers only the host defaults, and App Service captures the Console provider's formatted text. The numbers are readable and greppable as-is; querying or summing them needs Application Insights or similar added first (which has its own ingestion cost).
  **Never throws.** `Report` runs after the inference is paid for and before the reply is sent, inside the caller's try/catch, so a failing log sink would otherwise cost the user an answer they were billed for. It swallows everything.
  **Logs counts, never prices.** Rates change and vary by region, so a hardcoded price would quietly produce confident wrong figures.
  **Nullable counts are not coerced to zero.** A null means the provider did not report that detail, which is not the same as reporting none — flattening them would make "caching is off" indistinguishable from "caching was never measured".
  Usage is **summed across tool round-trips** by the function-invoking client, not by this reporter, which reads `response.Usage` verbatim. A tool call resends the whole prompt, so one logged line already covers total consumption for that reply rather than just the final call. `UsageAggregationTests` verifies the summing against a scripted transport and separately asserts production's chain contains a function-invoking client.
  Reading hazard: when only some calls in a multi-round-trip reply report cached-token detail, the aggregate mixes scopes, so a `cached / input` ratio is only trustworthy if every call reported. Azure includes the detail on every call in practice.
- **SystemPromptProvider** (`ISystemPromptProvider`) — Loads and caches the system prompt from `Resources/system-prompt.txt`, replacing `{BotName}` with the configured bot name.
- **ConversationBuilder** (`IConversationBuilder`) — Assembles the prompt: a stable system message, then a volatile "live context" system message (current time, who is speaking, whether the setting is public, remembered facts), then channel history. **The split is deliberate** — keeping the large prompt byte-identical between calls keeps it eligible for prompt caching, so don't fold live context back into the main system message.
- **DiscordChannelHistoryProvider** (`IChannelHistoryProvider`) — Fetches and normalises recent channel messages (ordered by snowflake `Id`, not timestamp), mapping the bot's own messages to `ChatRole.Assistant`. Owns the single `Describe` mapping so callers never re-implement mention stripping.
- **MessageContextAccessor** (`IMessageContextAccessor`) — `AsyncLocal`-backed ambient `MessageContext` (requester, channel, guild) that flows into tool invocations. Tools read the requester from here rather than from an AI-supplied parameter, so prompt injection cannot spoof who is asking.
- **MessageContentProcessor** (`IMessageContentProcessor`) — Strips bot mentions, resolves user mentions to display names, and extracts author display names.
- **MessageSplitter** — Static utility that splits messages exceeding Discord's 2000-char limit on newline boundaries.
- **DiscordMessageSender** (`IMessageSender`) — Sends AI responses back to Discord, splitting as needed.
- **DiscordGateway** (`IDiscordGateway`) — The narrow slice of Discord the outbound path needs (current user id, connection state, resolve user, resolve message channel), each falling back to REST when the socket cache misses. Exists so the guardrail chokepoint can be tested.
- **DiscordUserResolver** (`IUserResolver`) — Ranked name lookup across guilds the requester shares with the bot, excluding bots and de-duplicated by user id; also answers `SharesGuildWith`.
- **DiscordOutboundMessenger** (`IOutboundMessenger`) — The only path for proactive sends *and* for scheduling them. Enforces all four guardrails (see below) on both. Depends on `IDiscordGateway` rather than `DiscordSocketClient` so delivery is testable; keep it that way, since taking the concrete client is what previously left `DeliverAsync` with no behavioural coverage at all.
- **SlidingWindowRateLimiter** (`IOutboundRateLimiter`) — Per-user hourly cap on proactive sends, with `Refund` for actions refused after authorisation. A limit of `0` disables sending and must refuse rather than inspect an empty window. The per-user entry list is deliberately never removed from the dictionary: locking on it is only safe because `GetOrAdd` always returns the same instance.
- **BlobMemoryStore** / **BlobScheduledMessageStore** (`IMemoryStore`, `IScheduledMessageStore`) — Blob-backed persistence built on `BlobJsonDocumentStore<T>`.
- **BlobJsonDocumentStore\<T\>** (`IJsonDocumentStore<T>`) — Shared read-modify-write helper using ETag optimistic concurrency (`IfMatch`, or `IfNoneMatch: *` to create), retrying on 409/412, with an in-process semaphore to avoid self-conflict.
  **`MutateAsync` may invoke its callback more than once.** A lost write is retried against freshly loaded content, so a callback must reset any state it captures *at entry* — otherwise an abandoned attempt's outcome is reported as though it was committed. This caused two real bugs: a reminder reported as scheduled that did not exist, and an announced eviction that never happened. `BlobStoreRetryTests` pins both via a fake that replays the callback.
- **ScheduledMessageDispatcher** — `BackgroundService` polling every 30s. **Claims due messages before delivering them**, so a crash mid-flight loses a reminder rather than sending duplicates — which is also why every delivery failure must be logged. Does not claim until the gateway is `Connected`.
- **AiToolRegistry** (`IAiToolRegistry`) — Centralizes AI tool registration. Creates `AIFunction` wrappers via `AIFunctionFactory` and exposes them via `GetTools()`.

### Proactive messaging guardrails

`DiscordOutboundMessenger` is the chokepoint, deliberately: guardrails live in the service rather than in prompt instructions, so the model cannot be talked out of them.

1. **Attribution** — every outbound message gets a `-#` subtext footer naming the requester. Non-optional.
2. **No permission escalation** — posting to a channel is refused unless the *requester* can themselves view and send there.
3. **Rate limiting** — per-requester hourly cap.
4. **Shared guild required** — DMs only to users who share a server with the requester, and never to bots. `DiscordUserResolver.FindCandidates` excludes bots so this cannot be sidestepped through name resolution.

**Scheduling goes through the same chokepoint and obeys the same rules.** `IOutboundMessenger.ScheduleAsync` owns scheduling precisely so the guardrails cannot be skipped:

- The rate limiter is consumed **when the errand is accepted**, not when it is delivered. `MaxScheduledMessagesPerUser` caps queue depth only; on its own it is not a rate limit, because delivery frees a slot — ten reminders due in 31 seconds would otherwise loop forever at roughly ten sends per minute.
- `DeliverAsync` **re-checks authorisation at delivery**, since it may have been established up to a year earlier. A requester who lost their role, left, or was banned no longer gets posts sent in their name. The check branches on `IGuildChannel`, **not** `SocketGuildChannel` — a channel resolved over REST is a `RestTextChannel`, which is not a socket guild channel and would skip the check entirely.
- Channel resolution yields `IMessageChannel`, **not** `SocketTextChannel`. `SocketDMChannel` is not a `SocketTextChannel`, so narrowing that type silently discards every reminder scheduled inside a DM. `OutboundSchedulingTests` covers this behaviourally, through `IDiscordGateway`.
- `ScheduleAsync` is the only path that turns a model-supplied *name* into a recipient, so an ambiguous name is refused rather than resolved to whoever sorted first. `SendDirectMessage` takes an explicit user id and `FindUser` returns all candidates for disambiguation.
- The rate limiter is **refunded** when the action is refused after authorisation (queue full, or the store throwing). Without that, a refusal costs budget for something that never happened — and because the model retries after a refusal, it compounds.
- Delivery failures are logged. Because `ClaimDueAsync` deletes before delivering, an unlogged failure is untraceable data loss. `ScheduledMessageDispatcher` also refuses to claim until the gateway reports `Connected`, so a restart with overdue errands does not drain the queue against an empty channel cache.

### AI Tool System (`MonocoBot/Tools/`)

Tool classes are registered in DI and wrapped by `AiToolRegistry`. Methods use `[Description]` attributes for AI discovery. The function-invoking middleware in the chat client chain handles automatic tool invocation.

**Do not list tools in `system-prompt.txt`.** Names and descriptions already reach the model through `ChatOptions.Tools`; duplicating them in the prompt previously drifted out of sync and advertised three Steam tools that did not exist. The prompt carries usage *policy* only.

Available tools:
- **WebSearchTools** — `SearchWeb` (DuckDuckGo HTML scraping, no API key), `ReadWebPage` (HTML fetch + cleanup, 4000-char limit).
  Scraping means the layout can change under us, so **a failed scrape must never read as an empty result set**: a missing results container returns an explicit "search is not working" message telling the model not to guess, while DuckDuckGo's own `no-results` block returns a genuine "no results found". Conflating the two is what made a silently broken tool look like an empty internet. A keyed search API was tried and rejected — Brave now requires a card on file and caps the free credit at roughly 1,000 searches a month, which is not worth it here.
- **SteamTools** — `LookupSteamPrice` (Steam Store API). Passes a country code so Steam returns real regional pricing. **Never FX-convert a Steam price.** Regional prices are set independently, so converting by exchange rate invents a figure Steam would never charge. When Steam answers in a different currency than was requested — which happens because `CurrencyHelper.GetSteamCountryCode` falls back to `za` for unmapped currencies — report Steam's own currency and say so. `CurrencyHelper` deliberately has no exchange-rate helper; do not add one back.
- **DateTimeTools** — `ConvertTimezone`. There is deliberately no "what time is it" tool; the current time is injected into the live context instead, because cheap models forget to call it.
- **WeatherTools** — `GetCurrentWeather`, `GetWeatherForecast` (Open-Meteo API, 1–7 day forecasts).
- **ConversationTools** — `ReadChannelHistory`, for reaching further back than the injected window.
- **MemoryTools** — `Remember`, `Recall`, `Forget`. Reads the requester from the ambient context, never from a model-supplied argument.
- **DirectoryTools** — `FindUser` (name → user ID and mention syntax).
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

- `MessageContext.cs`, `ChannelMessage.cs`, `ResolvedUser.cs`, `ScheduledMessage.cs` — internal domain records.
- `Memory/` — `MemoryEntry`, `MemoryScope`, `MemoryDocument`, `MemoryWriteResult`.
- `Steam/SteamModels.cs` — Steam Store API response types.
- `Weather/WeatherModels.cs` — Open-Meteo geocoding and weather response types.

### Constants & Resources

- `Constants.cs` — `DiscordMaxMessageLength` (2000), `BotUserAgent`, `BrowserUserAgent`.
- `Resources/system-prompt.txt` — Monoco's personality prompt. Copied to output directory at build time.

## Testing

`MonocoBot.Tests/` — xUnit tests with NSubstitute for mocks and Flurl.Http test fixtures for HTTP mocking.

Covers: MessageSplitter, MessageContentProcessor, SystemPromptProvider, SlidingWindowRateLimiter (including refund and zero-limit), MemoryTools and ConversationBuilder (scoping and the DM-privacy invariant), DiscordOutboundMessenger (scheduling guardrails and delivery-time re-authorisation), BlobMemoryStore/BlobScheduledMessageStore (mutation-retry correctness), MessengerTools (invariant timestamp parsing), ChatOptionsFactory (reasoning-effort wire format), ChatUsageReporter (token logging), usage aggregation across round-trips, DateTimeTools, CurrencyHelper, SteamTools, WeatherTools, WebSearchTools.

`Support/ScriptedChatTransport` is the shared fake HTTP transport for the OpenAI client: it captures outgoing request bodies and replies with scripted completions, so the real Microsoft.Extensions.AI mapping and the function-invocation middleware run without a live endpoint. Build its JSON fixtures with the serializer rather than interpolated raw strings — brace escaping there is easy to get subtly wrong and fails confusingly. `Support/RecordingLogger` captures log entries with their structured state so tests assert on individual property values, not formatted strings.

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