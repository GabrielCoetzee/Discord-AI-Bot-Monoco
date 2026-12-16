# Architecture

Monoco is a Discord bot on .NET 10, Discord.Net and Microsoft.Extensions.AI / Semantic Kernel, with a pluggable AI provider (OpenAI, Azure OpenAI or Ollama). It answers when addressed, occasionally joins a conversation unprompted, and carries messages and reminders between people.

This page is the map: where to start reading, what each feature owns, and the rules that span features. The reasoning behind each rule lives in the CLAUDE.md of the folder that enforces it.

## Where to start

Three things set the bot in motion. The first and third start in the hosted services `Program.cs` registers; the second cannot be found by following calls at all:

```
1. Discord message → Replies/Concrete/DiscordBotService.cs, OnMessageReceivedAsync
     addressed?  → RespondAsync: ConversationBuilder → IChatClient → ChatUsageReporter → ReplyDelivery → DiscordMessageSender
     otherwise   → AmbientParticipationGate, then the same pipeline with fewer tools and no follow-ups, and it may stay silent
2. The model       → a tool listed in Ai/Concrete/AiToolRegistry.cs, e.g. MessengerTools → DiscordOutboundMessenger
3. 30-second timer → Errands/Concrete/ScheduledMessageDispatcher.cs → DiscordOutboundMessenger.DeliverAsync
```

Start with `OnMessageReceivedAsync`: its twenty-odd lines are the bot's whole top-level decision, and each line of `RespondAsync` names the next file to open. A message counts as addressed when it @mentions the bot, is a DM, replies to something the bot said, or names it plainly (`BotAddressDetector`). Some addressed messages stop before `RespondAsync` and never reach the model: an empty one gets a canned greeting, and `AddressedCommands` answers a few words itself. `clear`, `reset` or `forget me` asks the requester to answer `forget me` before their user-scope memories are wiped, and their next message to the bot answers whatever is held for them: the word it was held under, such as `send` for a message held in a DM, carries it out, and anything else drops it, as does a message written before they had been shown what it answers, which they are told. A message held in a DM is shown to the requester by `ReplyDelivery`, after the model's answer, as a follow-up the turn left (`MessageContext.FollowUps`).

Following calls stops working at the model. Nothing in the code calls a tool method: `AiToolRegistry` hands the tools to the model, and the function-invoking chat client calls whichever one the model picks, so Find Usages on a tool leads only to the registry. Tools also learn who asked from `MessageContextAccessor`, an `AsyncLocal` that `DiscordBotService` sets just before calling the model, rather than from a parameter.

Go To Definition on an injected service lands on its interface in the feature's `Abstract/` folder; Go To Implementation (Ctrl+F12) goes straight to the class.

`Program.cs` registers each feature with one call (`AddReplies()` through `AddLookups()`; `Storage/` has none, since `AddMemory()` and `AddErrands()` build their stores on it) and the two hosted services itself, so it doubles as a table of contents. It also maps the `/health` endpoint, on `Bot:HealthPort`.

## Features

| Folder | What it owns | Start with |
|---|---|---|
| `Replies/` | How a message becomes an answer: the inbound pipeline and sending the reply | `DiscordBotService` |
| `Turns/` | Who a turn is for and what started it: requester, channel, server, whether anyone asked, which links reached it, what follows its reply, and what waits on the requester's word | `MessageContextAccessor`, `PendingConfirmations` |
| `Conversation/` | What the model is shown: system prompt, live context, channel history, image attachments | `ConversationBuilder` |
| `Participation/` | Whether to speak: deciding a message was addressed to the bot, and the gate on unprompted replies | `BotAddressDetector`, `AmbientParticipationGate` |
| `Ai/` | The chat client, per-request options, the tool registry, token-usage logging | `AiToolRegistry`, `ChatOptionsFactory` |
| `Mentions/` | Turning names the model writes into mentions that notify, spotting the group pings that get suppressed, and stripping duplicate greetings | `GuildMentionRewriter`, `SalutationStripper` |
| `Errands/` | Proactive DMs, channel posts and scheduled reminders, behind one guarded chokepoint | `DiscordOutboundMessenger` |
| `Memory/` | Long-term facts about people and servers | `MemoryTools`, `BlobMemoryStore` |
| `Guilds/` | Finding people and channels across the servers a requester shares with the bot | `DiscordUserResolver`, `DiscordChannelResolver` |
| `Time/` | The configured time zone every clock the model reads is expressed in | `BotTimeZone` |
| `Storage/` | The blob-backed JSON document store, with optimistic concurrency | `BlobJsonDocumentStore` |
| `Lookups/` | Web search, Steam prices and weather | `WebSearchTools`, `SteamTools`, `WeatherTools` |

Each folder holds `Abstract/` (interfaces), `Concrete/` (implementations, the feature's AI tool and its `AddX` registration) and `Models/` (records and other data types), whichever it needs, all in one namespace: `MonocoBot.<Feature>`. `MonocoBot.Tests` mirrors the folders, without the subfolders. `Turns/` is a leaf: eight features read the turn's context, so it imports none of them.

Outside the features: `Configuration/BotOptions.cs` holds the settings; `Constants.cs` holds Discord's 2000-character limit, the user agents and the silence sentinel (`[silence]`); `Resources/system-prompt.txt` is the persona prompt, copied to the output directory at build time.

## Rules that span features

All but the last are enforced in code, and most are pinned by tests; the last is a rule for whoever writes the prompt and the tool descriptions. The folder in brackets holds the reasoning.

- **Conversation history is not stored in-process.** Every turn re-reads the channel from Discord, so context survives restarts; Blob storage holds only distilled long-term facts. (`Conversation/`)
- **Every proactive send and every scheduled errand goes through `DiscordOutboundMessenger`.** It attributes the message to the requester, refuses a channel the requester could not post in themselves, rate-limits per requester, sends DMs only to people who share a server with the requester and never to bots, and suppresses `@everyone`, `@here` and role pings. A scheduled errand is re-authorised when it is delivered. From a DM, a message for anyone but the requester is shown to them as written once the reply has gone, and goes, as shown, only if their next message to the bot, written once it has all arrived, with nothing else posted there since and not as a reply to something already answered, says `send`; and nothing sent into a DM gets a link preview. (`Errands/`)
- **Ordinary replies suppress group pings too**, in `DiscordMessageSender`, which must therefore set `MentionRepliedUser = true` explicitly. (`Replies/`)
- **Facts learned in a DM never surface in a public channel.** Enforced separately on write (`MemoryTools.Remember`, and what `BlobMemoryStore.AddAsync` may match or evict), read (`ConversationBuilder.LoadMemoriesAsync` across every scope, and `Recall`) and delete (`Forget`, and the replies to the `forget me` command), and each side must hold on its own. Nor can the model carry them out of a DM by itself: a message for anyone else waits for the requester's `send` (`DiscordOutboundMessenger`), nothing sent into a DM gets a link preview, `ReadWebPage` there opens only a link the requester wrote or a search returned, following a redirect only to another such link, and a search, a price lookup and a weather lookup each go to one fixed service and no further. (`Memory/`; also `Errands/`, `Lookups/`, `Turns/`)
- **An unprompted turn acts in nobody's name.** It gets no tool that sends, schedules, remembers, forgets or lists channels, and no shared-server list in its live context; `Remember` and `FindChannel` also refuse on `MessageContext.IsUnprompted` themselves. No test pins that `DiscordBotService` passes the ambient tool set. (`Ai/`; also `Memory/`, `Guilds/`, `Conversation/`, `Participation/`)
- **Tools take the requester from `MessageContextAccessor`, never from a model-supplied argument**, so prompt injection cannot spoof who is asking. (`Turns/`)
- **The six clocks the model tells the time by are in `Bot:TimeZone`, not UTC**: the live context, transcript stamps, the system prompt's description of them, `ReadChannelHistory`, the scheduling confirmation, and `Recall`'s recorded dates. Change one and all of them must change. (`Time/`)
- **`reasoning_effort` reaches the provider only through `ChatOptions.RawRepresentationFactory`.** Set through `AdditionalProperties` it is silently dropped, and `ReasoningEffortWireTests` is the only thing that would notice. (`Ai/`)
- **`IJsonDocumentStore.MutateAsync` may run its callback more than once**, so a callback resets any state it captures at entry. (`Storage/`)
- **Tagging the wrong person is worse than tagging nobody.** On a reply, a plain `@Name` becomes a real mention only for a complete, unambiguous name, never on an unprompted turn, and never for `@everyone` or `@here`. (`Mentions/`)
- **Anything the code already guarantees is stated to the model as a fact, never as an instruction**, and tools are not listed in the system prompt, since their names and descriptions already reach the model. (`Resources/`, `Errands/`)
