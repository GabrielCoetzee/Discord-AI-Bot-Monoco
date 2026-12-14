namespace MonocoBot.Memory;

public record MemoryWriteResult(bool Stored, string? EvictedFact);
