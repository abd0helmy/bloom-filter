namespace IsUsernameTakenBloom.Filters;

public sealed class BloomFilterOptions
{
    public ulong ExpectedItems { get; init; } = 100_000;

    public double FalsePositiveProbability { get; init; } = 0.01;
}