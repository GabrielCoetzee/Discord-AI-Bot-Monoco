# Monoco - Discord - AI Bot 🤖

![Monoco](https://github.com/user-attachments/assets/d1ae75c0-9276-4257-bb01-742450f43f2d)

Monocoo (name adjustable in appsettings) is an AI-powered Discord bot built with .NET 10. It uses large language models (OpenAI, Azure OpenAI, or Ollama) combined with [Microsoft Semantic Kernel](https://github.com/microsoft/semantic-kernel) to provide a conversational assistant with tool-calling capabilities — all wrapped in the charming personality of **Monoco**, the adorable companion from *Expedition 33*.

Mention the bot or DM it and it will respond with context-aware, multi-turn conversation powered by your chosen AI provider.

## Features

- **Multi-provider AI** — Supports OpenAI, Azure OpenAI (Azure AI Foundry), and local Ollama models.
- **Reads the room** — Builds each reply from the surrounding channel conversation fetched live from Discord, not just the message that mentioned him, so he follows what's actually being discussed. He can also read further back on request.
- **Long-term memory** — Remembers durable facts about companions and the server across restarts, backed by Azure Blob Storage. Anything learned in a DM stays private and never surfaces in a public channel. Say `clear`, `reset`, or `forget me` to wipe what he remembers about you.
- **Herald duties** — Ask him to DM someone or post in a channel on your behalf. Every delivered message names who asked, he refuses to post anywhere you couldn't post yourself, and sends are rate-limited per person.
- **Scheduled reminders** — "Remind us about game night on Friday at 8pm", delivered into the current channel, or privately to a named person. Pending reminders survive a restart, count against your hourly send budget, and are re-checked against your permissions before delivery.
- **Web search & page reading** — Search the web (via DuckDuckGo, no API key needed) and fetch the text content of any public URL.
- **Steam pricing** — Look up a game's current Steam price and discount, using real regional pricing.
- **Weather & timezones** — Current conditions, short forecasts, and timezone conversion.
- **Long message handling** — Automatically splits responses that exceed Discord's 2000-character limit.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- A Discord bot token ([Discord Developer Portal](https://discord.com/developers/applications))
- An AI provider API key — **one** of:
  - [OpenAI API key](https://platform.openai.com/account/api-keys)
  - [Azure OpenAI](https://learn.microsoft.com/azure/ai-services/openai/) endpoint + key
  - A running [Ollama](https://ollama.com/) instance (no key required)
- *(Optional)* An Azure Storage account connection string for long-term memory and scheduled reminders. Without it the bot runs fine, but those tools report themselves unconfigured.

## Configuration

The bot reads settings from `appsettings.json` and supports [.NET User Secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) for local development (secrets ID: `monocobot-dev`).

### appsettings.json

```json
{
  "Bot": {
    "Name": "Monoco",
    "DiscordToken": "",
    "AiProvider": "azure",
    "AiModel": "gpt-5-mini",
    "AiApiKey": "",
    "AiEndpoint": "",
    "AiTemperature": null,
    "AiReasoningEffort": "low",
    "HealthPort": 8080,
    "ChannelHistoryWindow": 15,
    "MaxChannelHistoryFetch": 100,
    "StorageConnectionString": "",
    "StorageContainerName": "monoco",
    "MaxMemoriesPerSubject": 30,
    "MaxOutboundMessagesPerHour": 10,
    "MaxScheduledMessagesPerUser": 10
  }
}
```

| Setting | Description |
|---|---|
| `Name` | The bot's display name used in the system prompt. |
| `DiscordToken` | Your Discord bot token. |
| `AiProvider` | `"openai"`, `"azure"`, or `"ollama"`. |
| `AiModel` | The model/deployment name (e.g., `gpt-5-mini`). |
| `AiApiKey` | API key for OpenAI or Azure OpenAI. Not needed for Ollama. |
| `AiEndpoint` | Required for Azure and Ollama (e.g., `http://localhost:11434/v1`). |
| `AiTemperature` | Model temperature. Must be `null` on reasoning models — see below. |
| `AiReasoningEffort` | `"minimal"`, `"low"`, `"medium"`, or `"high"` for reasoning models. Leave empty to use `AiTemperature` instead. |
| `HealthPort` | Port for the `/health` endpoint (default: `8080`). |
| `ChannelHistoryWindow` | Recent channel messages included in each prompt (default: `15`). |
| `MaxChannelHistoryFetch` | Ceiling on the deep-dig history tool (default: `100`). |
| `StorageConnectionString` | Azure Storage connection string for memory and reminders. Both are disabled without it. |
| `StorageContainerName` | Blob container name (default: `monoco`). |
| `MaxMemoriesPerSubject` | Facts kept per subject before the oldest is evicted (default: `30`). |
| `MaxOutboundMessagesPerHour` | Per-person cap on proactive DMs and channel posts (default: `10`). |
| `MaxScheduledMessagesPerUser` | Per-person cap on pending reminders (default: `10`). |

> **Temperature and reasoning effort are mutually exclusive.** Reasoning models (`gpt-5-mini`, `o`-series) reject `temperature` with a 400 error. When `AiReasoningEffort` is set the bot sends `reasoning_effort` and omits temperature entirely. On a non-reasoning model like `gpt-4.1-mini`, clear `AiReasoningEffort` and set `AiTemperature` instead.

### Using User Secrets (recommended for development)

```bash
cd MonocoBot
dotnet user-secrets set "Bot:DiscordToken" "your-discord-token"
dotnet user-secrets set "Bot:AiApiKey" "your-api-key"
dotnet user-secrets set "Bot:AiEndpoint" "https://your-azure-openai-endpoint.openai.azure.com/"
dotnet user-secrets set "Bot:StorageConnectionString" "your-storage-connection-string"
```

## Building & Running

```bash
# Restore dependencies and build
dotnet build

# Run the bot
dotnet run --project MonocoBot
```

The bot will log in to Discord and print a message like:

```
Monoco is online — connected to 3 server(s).
```

## Debugging

### Visual Studio

1. Open the solution in Visual Studio.
2. Make sure `MonocoBot` is set as the startup project.
3. Set your secrets via **right-click project → Manage User Secrets** or the `dotnet user-secrets` CLI.
4. Press **F5** to start debugging. Breakpoints, watch windows, and the Output window all work as expected.

### VS Code

1. Open the repository folder.
2. Ensure the [C# Dev Kit](https://marketplace.visualstudio.com/items?itemName=ms-dotnettools.csdevkit) extension is installed.
3. Configure secrets as described above.
4. Use the **Run and Debug** panel (`Ctrl+Shift+D`) and select the .NET launch configuration.

### CLI

```bash
dotnet run --project MonocoBot
```

Attach a debugger to the running process if needed, or add `Debugger.Launch()` temporarily.

## Deployment

### As a systemd service (Linux)

1. Publish a self-contained build:

   ```bash
   dotnet publish MonocoBot -c Release -o ./publish
   ```

2. Copy the `publish` folder to your server.

3. Create a systemd unit file (`/etc/systemd/system/monocobot.service`):

   ```ini
   [Unit]
   Description=MonocoBot Discord Bot
   After=network.target

   [Service]
   WorkingDirectory=/opt/monocobot
   ExecStart=/opt/monocobot/MonocoBot
   Restart=always
   RestartSec=10
   Environment=Bot__DiscordToken=your-token
    Environment=Bot__AiApiKey=your-key
    Environment=Bot__AiProvider=azure
    Environment=Bot__AiEndpoint=https://your-azure-openai-endpoint.openai.azure.com/

   [Install]
   WantedBy=multi-user.target
   ```

4. Enable and start:

   ```bash
   sudo systemctl enable monocobot
   sudo systemctl start monocobot
   ```

### As a Docker container

Create a `Dockerfile` in the repository root:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish MonocoBot -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENTRYPOINT ["./MonocoBot"]
```

Build and run:

```bash
docker build -t monocobot .
docker run -d --name monocobot \
  -e Bot__DiscordToken=your-token \
  -e Bot__AiApiKey=your-key \
  -e Bot__AiProvider=azure \
  -e Bot__AiModel=gpt-5-mini \
  -e Bot__AiEndpoint=https://your-azure-openai-endpoint.openai.azure.com/ \
  monocobot
```

### On Windows

Publish and run as a Windows Service, a scheduled task, or simply run the executable directly:

```bash
dotnet publish MonocoBot -c Release -o ./publish
./publish/MonocoBot.exe
```

Set configuration via environment variables prefixed with `Bot__` (double underscore), e.g. `Bot__DiscordToken`.

## Project Structure

```
MonocoBot/
├── Configuration/
│   └── BotOptions.cs            # Strongly-typed configuration model
├── Models/                      # Domain records and external API DTOs
├── Resources/
│   └── system-prompt.txt        # Monoco's personality prompt
├── Services/
│   ├── Abstract/                # Interfaces only
│   └── Concrete/                # Implementations
│       ├── DiscordBotService.cs           # Hosted service — Discord events, orchestration
│       ├── ConversationBuilder.cs         # Prompt assembly (stable prefix + live context + history)
│       ├── DiscordChannelHistoryProvider.cs  # Live conversation context from Discord
│       ├── BlobMemoryStore.cs             # Long-term memory (ETag optimistic concurrency)
│       ├── DiscordOutboundMessenger.cs    # Proactive sends + all guardrails
│       └── ScheduledMessageDispatcher.cs  # Reminder delivery loop
├── Tools/
│   ├── ConversationTools.cs     # Deep-dig channel history
│   ├── DateTimeTools.cs         # Timezone conversion
│   ├── DirectoryTools.cs        # Name → user ID lookup
│   ├── MemoryTools.cs           # Remember / Recall / Forget
│   ├── MessengerTools.cs        # DM, channel post, scheduled message
│   ├── SteamTools.cs            # Steam store pricing
│   ├── WeatherTools.cs          # Current weather and forecasts
│   └── WebSearchTools.cs        # DuckDuckGo search and web page reader
├── appsettings.json             # Default configuration
├── Program.cs                   # Host builder, DI setup, AI provider selection
└── MonocoBot.csproj             # Project file (.NET 10)
```

## License

See the repository for license information.
