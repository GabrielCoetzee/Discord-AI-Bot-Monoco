namespace MonocoBot.Models.Memory;

public record MemoryWriteResult(bool Stored, string? EvictedFact);
