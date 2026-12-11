using Microsoft.Extensions.AI;
using MonocoBot.Tools;

namespace MonocoBot.Services;

public class AiToolRegistry : IAiToolRegistry
{
    private readonly IReadOnlyList<AITool> _tools;

    public AiToolRegistry(
        WebSearchTools webSearchTools,
        SteamTools steamTools,
        DateTimeTools dateTimeTools,
        WeatherTools weatherTools,
        ConversationTools conversationTools,
        MemoryTools memoryTools,
        DirectoryTools directoryTools,
        MessengerTools messengerTools)
    {
        _tools =
        [
            AIFunctionFactory.Create(webSearchTools.SearchWeb),
            AIFunctionFactory.Create(webSearchTools.ReadWebPage),
            AIFunctionFactory.Create(steamTools.LookupSteamPrice),
            AIFunctionFactory.Create(dateTimeTools.ConvertTimezone),
            AIFunctionFactory.Create(weatherTools.GetCurrentWeather),
            AIFunctionFactory.Create(weatherTools.GetWeatherForecast),
            AIFunctionFactory.Create(conversationTools.ReadChannelHistory),
            AIFunctionFactory.Create(memoryTools.Remember),
            AIFunctionFactory.Create(memoryTools.Recall),
            AIFunctionFactory.Create(memoryTools.Forget),
            AIFunctionFactory.Create(directoryTools.FindUser),
            AIFunctionFactory.Create(messengerTools.SendDirectMessage),
            AIFunctionFactory.Create(messengerTools.SendChannelMessage),
            AIFunctionFactory.Create(messengerTools.ScheduleMessage),
        ];
    }

    public IReadOnlyList<AITool> GetTools() => _tools;
}
