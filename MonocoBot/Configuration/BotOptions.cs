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

    public string StorageConnectionString { get; set; } = "";
    public string StorageContainerName { get; set; } = "monoco";
    public int MaxMemoriesPerSubject { get; set; } = 30;

    public int MaxOutboundMessagesPerHour { get; set; } = 10;
    public int MaxScheduledMessagesPerUser { get; set; } = 10;
}
