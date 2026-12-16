namespace MonocoBot.Errands;

/// <summary>
/// What became of an errand, told twice: to the model that asked for it, which is told what to say about it, and
/// to the requester who released it with their word, who is told only what happened.
/// </summary>
public record ErrandReport(string ForModel, string ForRequester)
{
    private const string RefusedPrefix = "Refused: ";

    public static ErrandReport Refused(string refusal)
        => new(refusal, $"❌ Not sent: {(refusal.StartsWith(RefusedPrefix) ? refusal[RefusedPrefix.Length..] : refusal)}");
}
