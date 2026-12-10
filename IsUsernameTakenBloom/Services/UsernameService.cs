using IsUsernameTakenBloom.Filters;
using IsUsernameTakenBloom.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace IsUsernameTakenBloom.Services;

public class UsernameService(
    BloomFilter bloomFilter,
    UsernameRepository repository)
{
    public async Task<(bool IsTaken, bool HitDatabase)> IsTakenAsync(string username)
    {
        username = username.ToLowerInvariant();

        if (!bloomFilter.MightContain(username))
            return (false, false);

        bool isTaken = await repository.ExistsAsync(username);
        return (isTaken, true);
    }

    public async Task<bool> RegisterAsync(string username)
    {
        username = username.ToLowerInvariant();

        var (isTaken, _) = await IsTakenAsync(username);
        if (isTaken)
            return false;

        try
        {
            await repository.AddAsync(username);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            bloomFilter.Add(username);
            return false;
        }

        bloomFilter.Add(username);

        return true;
    }

    public async Task InitializeAsync()
    {
        var usernames = await repository.GetAllAsync();

        foreach (var username in usernames)
            bloomFilter.Add(username);
    }
}