using Microsoft.Extensions.AI;
using MonocoBot.Conversation;
using MonocoBot.Errands;
using MonocoBot.Guilds;
using MonocoBot.Lookups;
using MonocoBot.Memory;
using MonocoBot.Time;

namespace MonocoBot.Ai;

public class AiToolRegistry : IAiToolRegistry
{
    private readonly IReadOnlyList<AITool> _tools;
    private readonly IReadOnlyList<AITool> _ambientTools;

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
        // Withheld when nobody asked. Every one of these acts in a person's name: the outbound
        // guardrails attribute a send to whoever happens to have spoken last and spend their
        // hourly budget, and Forget destroys memories. On an unprompted turn that person asked
        // for nothing, so none of it may be reached without them.
        //
        // Remember is withheld for the same reason. Passive learning was tried and taken back
        // out: a fact nobody asked to be kept has no owner, so it either lands in the wrong
        // person's memory or, if stored server-wide instead, carries whatever was said in one
        // channel into every other one. Overhearing is not consent to write it down.
        var requiresBeingAsked = new AITool[]
        {
            AIFunctionFactory.Create(messengerTools.SendDirectMessage),
            AIFunctionFactory.Create(messengerTools.SendChannelMessage),
            AIFunctionFactory.Create(messengerTools.ScheduleMessage),
            AIFunctionFactory.Create(memoryTools.Remember),
            AIFunctionFactory.Create(memoryTools.Forget),

            // Withheld for a different reason than the rest: FindChannel acts in nobody's name.
            // It lists channels filtered by the permissions of whoever merely spoke last, so on a
            // turn nobody asked for it invites naming a channel aloud that others present cannot
            // see. That it also has no send tool to feed is not the reason — it returns channel
            // links, which can be written into a reply with no send tool at all.
            AIFunctionFactory.Create(directoryTools.FindChannel)
        };

        _tools =
        [
            AIFunctionFactory.Create(webSearchTools.SearchWeb),
            AIFunctionFactory.Create(webSearchTools.ReadWebPage),
            AIFunctionFactory.Create(steamTools.LookupSteamPrice),
            AIFunctionFactory.Create(dateTimeTools.ConvertTimezone),
            AIFunctionFactory.Create(weatherTools.GetCurrentWeather),
            AIFunctionFactory.Create(weatherTools.GetWeatherForecast),
            AIFunctionFactory.Create(conversationTools.ReadChannelHistory),
            AIFunctionFactory.Create(memoryTools.Recall),
            AIFunctionFactory.Create(directoryTools.FindUser),
            .. requiresBeingAsked
        ];

        // Reference equality against the very instances appended above, so a renamed tool cannot
        // quietly slip back into the ambient set the way a name match would allow.
        _ambientTools = [.. _tools.Except(requiresBeingAsked)];
    }

    public IReadOnlyList<AITool> GetTools() => _tools;

    public IReadOnlyList<AITool> GetAmbientTools() => _ambientTools;
}
