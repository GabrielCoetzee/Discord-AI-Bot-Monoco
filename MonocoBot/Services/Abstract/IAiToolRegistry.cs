using Microsoft.Extensions.AI;

namespace MonocoBot.Services;

public interface IAiToolRegistry
{
    /// <summary>Everything the bot may do when someone has asked it something.</summary>
    IReadOnlyList<AITool> GetTools();

    /// <summary>
    /// The reduced set for a turn nobody asked for.
    /// </summary>
    IReadOnlyList<AITool> GetAmbientTools();
}
