namespace MonocoBot.Participation;

public static class ParticipationServiceCollectionExtensions
{
    public static IServiceCollection AddParticipation(this IServiceCollection services)
    {
        services.AddSingleton<IBotAddressDetector, BotAddressDetector>();

        // Singleton because it is the bot's memory of when it last spoke in each channel; a shorter
        // lifetime would reset every quiet period and remove the only bound on unprompted replies.
        services.AddSingleton<IAmbientParticipationGate, AmbientParticipationGate>();

        return services;
    }
}
