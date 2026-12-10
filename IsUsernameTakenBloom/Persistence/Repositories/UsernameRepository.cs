using IsUsernameTakenBloom.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace IsUsernameTakenBloom.Persistence.Repositories;

public class UsernameRepository(AppDbContext context)
{
    public Task<bool> ExistsAsync(string username)
    {
        return context.Usernames
            .AnyAsync(x => x.Value == username);
    }

    public async Task AddAsync(string username)
    {
        context.Usernames.Add(new Username
        {
            Value = username
        });

        await context.SaveChangesAsync();
    }

    public async Task<List<string>> GetAllAsync()
    {
        return await context.Usernames
            .Select(x => x.Value)
            .ToListAsync();
    }
}