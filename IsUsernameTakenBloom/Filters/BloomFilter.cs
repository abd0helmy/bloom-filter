using System.IO.Hashing;
using System.Text;
using Microsoft.Extensions.Options;

namespace IsUsernameTakenBloom.Filters;

public class BloomFilter
{
    private readonly ulong _bitArraySize;
    private readonly ulong[] _bitArray;
    private readonly uint _hashFunctionsCount;

    public BloomFilter(IOptions<BloomFilterOptions> options)
    {
        var opts = options.Value;

        if (opts.ExpectedItems == 0)
            throw new ArgumentException("ExpectedItems must be > 0");
        if (opts.FalsePositiveProbability is <= 0 or >= 1)
            throw new ArgumentException("FalsePositiveProbability must be between 0 and 1");

        _bitArraySize = BloomFilterCalculator.CalculateBitArraySize(
            opts.ExpectedItems, opts.FalsePositiveProbability);

        _hashFunctionsCount = BloomFilterCalculator.CalculateHashFunctionsCount(
            _bitArraySize, opts.ExpectedItems);

        _bitArray = new ulong[(_bitArraySize + 63) / 64];
    }

    public void Add(string item)
    {
        var (a, b) = GetHashes(item);
        for (ulong i = 0; i < _hashFunctionsCount; i++)
        {
            ulong idx = (a + i * b) % _bitArraySize;
            SetBit(idx);
        }
    }

    public bool MightContain(string item)
    {
        var (a, b) = GetHashes(item);

        for (ulong i = 0; i < _hashFunctionsCount; i++)
        {
            ulong idx = (a + i * b) % _bitArraySize;

            if (!IsBitSet(idx))
                return false;
        }

        return true;
    }

    private (ulong a, ulong b) GetHashes(string item)
    {
        string normalized = item.ToLowerInvariant();
        int maxBytes = Encoding.UTF8.GetMaxByteCount(normalized.Length);

        Span<byte> buffer = maxBytes <= 256
            ? stackalloc byte[256]
            : new byte[maxBytes];

        int len = Encoding.UTF8.GetBytes(normalized, buffer);
        ulong hash = XxHash3.HashToUInt64(buffer[..len]);

        ulong a = (uint)hash % _bitArraySize;
        ulong b = (hash >> 32) % _bitArraySize;
        if (b == 0) b = 1;
        return (a, b);
    }

    private void SetBit(ulong index)
    {
        int arrayIndex = (int)(index / 64);
        int bitPosition = (int)(index % 64);

        ulong mask = 1UL << bitPosition;

        Interlocked.Or(ref _bitArray[arrayIndex], mask);
    }

    private bool IsBitSet(ulong index)
    {
        int arrayIndex = (int)(index / 64);
        int bitPosition = (int)(index % 64);

        ulong mask = 1UL << bitPosition;

        return (Volatile.Read(ref _bitArray[arrayIndex]) & mask) != 0;
    }
}