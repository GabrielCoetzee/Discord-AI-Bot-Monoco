# Replies

How a Discord message becomes an answer: the inbound pipeline, the turn's context, and sending the reply. Rules that span features are in `ARCHITECTURE.md` at the repo root.

- **DiscordBotService** — Main hosted service. Handles Discord events and orchestrates message processing.
- **MessageContextAccessor** (`IMessageContextAccessor`) — `AsyncLocal`-backed ambient `MessageContext` (requester, channel, guild) that flows into tool invocations. Tools read the requester from here rather than from an AI-supplied parameter, so prompt injection cannot spoof who is asking.
- `MessageContext.IsUnprompted` marks a turn nobody asked for; tools read it to avoid acting in the name of whoever merely spoke last.
- **MessageSplitter** — Static utility that splits messages exceeding Discord's 2000-char limit on newline boundaries.
- **DiscordMessageSender** (`IMessageSender`) — Sends AI responses back to Discord, splitting as needed.

### Unprompted participation

The gate's own rules are in `Participation/CLAUDE.md`; these are the parts `DiscordBotService` carries out.

- **A turn that never returned a response refunds its permit; one that did does not.** `DiscordBotService` tracks this with an `inferenceCompleted` flag set after `GetResponseAsync` returns, and calls `RefundPermit` only from the failing branch. Note what the flag actually measures: a reply can span several billed calls through the function-invoking client, so a failure in a later tool round-trip still refunds even though the first call was paid for. Accepted — the alternative withholds the refund from a total outage, which is the case the refund exists for. Without it a ten-minute provider outage spends every permit on calls that produced nothing and leaves the bot mute for the rest of the hour — the same reasoning as `SlidingWindowRateLimiter.Refund`. The quiet period is deliberately *not* rolled back, so a channel whose turns keep failing does not retry on every message.
- **`NoteSpoke` for an addressed turn is called once in `OnMessageReceivedAsync`, not in the paths that send.** All three of those paths speak, including the error notice posted when a reply fails, and leaving it to them meant a failed reply never restarted the quiet period — so the bot could apologise and then interject unprompted on the very next message.
- An ambient failure says nothing to the channel. Nobody asked for an answer, so an error notice would be the bot interrupting a conversation to complain; the log is the right place. There is no typing indicator either, since silence is the common outcome and typing before saying nothing is a tell.

### Guardrail 5 on the reply path

The outbound half of the user-pings-only guardrail is in `Errands/CLAUDE.md`.

**`DiscordMessageSender` sets `MentionRepliedUser = true` explicitly.** Supplying allowed mentions at all changes the default for it, so adding the restriction without this silently stops a threaded reply notifying the person it answers. That it is Discord-side default behaviour rather than anything in this codebase makes it worth confirming in the app.

### Testing

`DiscordBotService`, `ConversationTools` and `DiscordChannelHistoryProvider` take the concrete `DiscordSocketClient`, so they have no behavioural coverage. The resolvers no longer do — they read the guild cache through `IGuildDirectory`, which is the pattern to follow for anything new that needs it. For `DiscordBotService`, the decisions it makes were pushed into `IBotAddressDetector`, `IAmbientParticipationGate`, `SilenceDetector` and `ParticipationChannel` precisely so they could be tested without it. Keep new decisions out of that class for the same reason — and note what still lives there and is therefore unpinned: which tool set is passed (`Create()` vs `CreateAmbient()`), the DM exclusion on the ambient path, the no-reply-reference choice, and when the permit is refunded. Nothing would fail if the ambient path quietly started passing the full tool set. Taking `IDiscordGateway` instead of the concrete client, as `DiscordOutboundMessenger` already does for this reason, would make those assertable.

Tests cover MessageSplitter, and mention suppression on the reply path (`MessageSenderMentionTests`), including that a reply still pings whoever it answers, and that the reply path reaches the mention rewriter before splitting.
