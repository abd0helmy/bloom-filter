namespace IsUsernameTakenBloom.Filters;

public static class BloomFilterCalculator
{
    public static ulong CalculateBitArraySize(ulong expectedItems,
        double falsePositiveProbability)
    {
        double ln2 = Math.Log(2);
        double m = -(expectedItems * Math.Log(falsePositiveProbability)) / Math.Pow(ln2, 2);

        return NextPrime((ulong)Math.Ceiling(m));
    }

    public static uint CalculateHashFunctionsCount(
        ulong bitArraySize,
        ulong expectedItems)
    {
        double k = ((double)bitArraySize / expectedItems)
                   * Math.Log(2);

        return (uint)Math.Max(1, Math.Round(k));
    }

    private static ulong NextPrime(ulong n)
    {
        if (n <= 2) return 2;
        if (n % 2 == 0) n++;
        while (!IsPrime(n)) n += 2;
        return n;
    }

    private static bool IsPrime(ulong n)
    {
        if (n % 2 == 0) return n == 2;
        for (ulong d = 3; d * d <= n; d += 2)
            if (n % d == 0)
                return false;
        return true;
    }
}