namespace IsUsernameTakenBloom.Persistence.Entities;

public class Username
{
    public long Id { get; set; }

    public string Value { get; set; } = null!;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}