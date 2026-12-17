namespace MonocoBot.Mentions;

public static class MentionsServiceCollectionExtensions
{
    public static IServiceCollection AddMentions(this IServiceCollection services)
    {
        services.AddSingleton<IMentionRewriter, GuildMentionRewriter>();

        return services;
    }
}
