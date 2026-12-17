# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

@ARCHITECTURE.md

Each feature folder under `MonocoBot/`, and `MonocoBot/Resources/`, has its own CLAUDE.md with the reasoning behind its rules. Claude Code loads one only when a file in that folder is read, so read it before changing that feature, and before changing a rule that `ARCHITECTURE.md` attributes to a folder other than the one being edited.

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
- **Times** — TimeZone (`Africa/Johannesburg`). See `MonocoBot/Time/CLAUDE.md`; UTC was the old behaviour and it put every reminder two hours out.
- **Unprompted participation** — AmbientParticipationEnabled (true), AmbientCooldownMinutes (10), AmbientMessagesBeforeSpeaking (4), MaxAmbientRepliesPerHour (20), AmbientDeniedChannelIds (empty). Denied ids must be *parent* channels: participation is keyed on the parent, so a thread's own id in that list does nothing.
- **Other** — HealthPort (8080).

`AiTemperature` and `AiReasoningEffort` are mutually exclusive: reasoning models (gpt-5-mini, o-series) reject `temperature` with a 400, so `ChatOptionsFactory` sends `reasoning_effort` instead and nulls the temperature whenever `AiReasoningEffort` is set. Clear `AiReasoningEffort` to go back to temperature-based sampling on a non-reasoning model.

Blob-backed persistence is optional. With `StorageConnectionString` empty the bot still starts, and the memory/scheduling tools report themselves unconfigured rather than throwing at startup (`UnconfiguredMemoryStore`, `UnconfiguredScheduledMessageStore`).

## Code Conventions

- **Feature folders:** Code is organised by feature, not by kind of file. Each feature is a folder under `MonocoBot/` with one namespace, `MonocoBot.<Feature>`; the `Abstract/`, `Concrete/` and `Models/` folders inside it add no namespace segment. The test project mirrors the feature folders (`MonocoBot.Tests/Errands`, namespace `MonocoBot.Tests.Errands`), filing each test under the feature whose rule it pins.

- **Separation of abstractions and implementations:** Interfaces and base classes must never share a file with concrete implementations. Within each feature, place them in separate folders — `Abstract/` for interfaces and base classes, `Concrete/` for implementations, `Models/` for records and other data types — and create a folder only when it has something to hold. For example: `Replies/Abstract/IMessageSender.cs` and `Replies/Concrete/DiscordMessageSender.cs`. A feature's AI tool class is an implementation and lives in its `Concrete/`.

- **Registration:** Each feature registers its own services in an `Add<Feature>()` extension method in its `Concrete/` folder, called from `Program.cs`. Hosted services are the exception: they are registered in `Program.cs` itself, so the entry points stay visible where reading starts. `Storage` has no `AddStorage()`: its document store is built by the stores that use it, inside `AddMemory()` and `AddErrands()`. `ServiceRegistrationTests` repeats the feature list rather than calling `Program.cs`, so a new feature goes into both.

- **Naming:** A feature must not share its name with a type that code uses unqualified. `MonocoBot.Directory` would hide `System.IO.Directory` from everything under `MonocoBot`, the tests included, which is why the directory feature is called `Guilds`.

- **Vertical spacing:** Separate logically distinct lines or blocks with a blank line to aid readability. For example, always follow a variable declaration with a blank line before the next logical statement.

## Strict Rules

- **Service lifetimes:** Do not default to `.AddSingleton` when registering new classes. Evaluate the appropriate lifetime (`Singleton`, `Scoped`, or `Transient`) on a case-by-case basis.

  In this application, all current services are correctly registered as Singletons. The root of the DI graph is `DiscordBotService` (a hosted service, which the runtime registers as Singleton). Any service injected into a Singleton must itself be Singleton to avoid captive dependencies — a shorter-lived instance held permanently inside a longer-lived one. Additionally, this is a Discord bot with no HTTP request scope, so `Scoped` has no natural boundary here. The rule still applies when adding new services: if a service is not a dependency of an existing Singleton and has no shared state, prefer `Transient`.

- **Comments:** Do not add comments unless they explain something that cannot be made clear through the code itself.
- **A prompt line is not a fix for a behaviour the model keeps getting wrong.** Before writing prompt text to fix a refusal, find what is actually firing — the reason a refusal names is frequently not the cause. When the prompt already says the right thing and the model does it anyway, stop rewording and look for the contradiction. Raising `AiReasoningEffort` (a runtime App Service setting) is a two-minute experiment to run before any prompt surgery. The three failed fixes that taught this are in `MonocoBot/Resources/CLAUDE.md`.

## Testing

`MonocoBot.Tests/` — xUnit tests with NSubstitute for mocks and Flurl.Http test fixtures for HTTP mocking.

Tests mirror the feature folders, and each feature's CLAUDE.md says what its tests cover. `ServiceRegistrationTests`, at the root of the test project, builds the container from every feature's `AddX` method and resolves every registration, the hosted services included, with storage configured and without. Only `ISystemPromptProvider` is substituted, because `SystemPromptProviderTests` rewrites the prompt file it reads. It is the only check on the wiring before the bot starts, though it cannot see a feature left out of `Program.cs` itself.

Classes that take the concrete `DiscordSocketClient` — `DiscordBotService`, `ConversationTools`, `DiscordChannelHistoryProvider` — have no behavioural coverage, and what that leaves unpinned in `DiscordBotService` is listed in `MonocoBot/Replies/CLAUDE.md`. New code reads Discord through an interface such as `IGuildDirectory` or `IDiscordGateway` instead, and keeps decisions out of `DiscordBotService`.

`Support/ScriptedChatTransport` is the shared fake HTTP transport for the OpenAI client: it captures outgoing request bodies and replies with scripted completions, so the real Microsoft.Extensions.AI mapping and the function-invocation middleware run without a live endpoint. Build its JSON fixtures with the serializer rather than interpolated raw strings — brace escaping there is easy to get subtly wrong and fails confusingly. `Support/RecordingLogger` captures log entries with their structured state so tests assert on individual property values, not formatted strings. `Support/StubImageLoader` states outright which attachments the model got to look at, so the builder's attachment behaviour is testable without HTTP.

When adding a test, check it can actually fail: a guard that only asserts framework type relationships, or that compares two values derived from the same unchanged source, passes just as happily against the bug it was written for.

CI builds and publishes only; it does not run the tests.

## Deployment

Deployed to Azure Web App ("Monoco-discord-bot") via GitHub Actions (`.github/workflows/main_monoco-discord-bot.yml`). Builds on ubuntu-latest with .NET 10.x, deploys via Azure OIDC.

App Service **"Always On" is required** — both for the Discord gateway connection and for `ScheduledMessageDispatcher` to keep polling for due reminders.
