namespace MonocoBot.Configuration;

public class BotOptions
{
    public string Name { get; set; } = "Monoco";
    public string DiscordToken { get; set; } = "";

    public string AiProvider { get; set; } = "openai";
    public string AiModel { get; set; } = "gpt-5-mini";
    public string AiApiKey { get; set; } = "";
    public string AiEndpoint { get; set; } = "";
    public float? AiTemperature { get; set; }
    public string AiReasoningEffort { get; set; } = "low";

    public int HealthPort { get; set; } = 8080;

    public int ChannelHistoryWindow { get; set; } = 15;
    public int MaxChannelHistoryFetch { get; set; } = 100;

    public int MaxImagesPerRequest { get; set; } = 4;
    public int MaxImageMegabytes { get; set; } = 8;

    public string StorageConnectionString { get; set; } = "";
    public string StorageContainerName { get; set; } = "monoco";
    public int MaxMemoriesPerSubject { get; set; } = 30;

    public int MaxOutboundMessagesPerHour { get; set; } = 10;
    public int MaxScheduledMessagesPerUser { get; set; } = 10;

    /// <summary>
    /// The zone the bot reads and writes times in, as an IANA id.
    /// </summary>
    /// <remarks>
    /// Discord exposes nobody's timezone, so there is nothing to resolve per person; UTC was the
    /// previous behaviour and it put every reminder two hours out for the people using it.
    /// </remarks>
    public string TimeZone { get; set; } = "Africa/Johannesburg";

    public bool AmbientParticipationEnabled { get; set; } = true;
    public int AmbientCooldownMinutes { get; set; } = 10;
    public int AmbientMessagesBeforeSpeaking { get; set; } = 4;
    public int MaxAmbientRepliesPerHour { get; set; } = 20;
    public List<ulong> AmbientDeniedChannelIds { get; set; } = [];
}
