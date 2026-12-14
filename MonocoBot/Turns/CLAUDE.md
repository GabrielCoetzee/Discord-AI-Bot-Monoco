# Turns

Who a turn is for and what started it: the requester, channel and server, whether anyone asked at all, and why a reply was produced. Rules that span features are in `ARCHITECTURE.md` at the repo root.

- **MessageContextAccessor** (`IMessageContextAccessor`) — `AsyncLocal`-backed ambient `MessageContext` (requester, channel, guild) that flows into tool invocations. Tools read the requester from here rather than from an AI-supplied parameter, so prompt injection cannot spoof who is asking.
- `MessageContext.IsUnprompted` marks a turn nobody asked for; tools read it to avoid acting in the name of whoever merely spoke last.
- **ReplyTrigger** — Why a reply was produced, recorded against token usage so the cost of unprompted participation can be told apart from the cost of answering someone.

**This folder depends on no other feature, and must stay that way.** It was split out of `Replies/` because seven features read the turn's context while `Replies/` reads four of those back, which made each of them a two-way namespace dependency. Anything imported here would bring that back.

### Testing

No tests of its own. The rules that read the context are pinned where they are enforced, against a substituted `IMessageContextAccessor`.
