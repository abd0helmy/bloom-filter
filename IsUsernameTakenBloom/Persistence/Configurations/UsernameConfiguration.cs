using IsUsernameTakenBloom.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IsUsernameTakenBloom.Persistence.Configurations;

public class UsernameConfiguration : IEntityTypeConfiguration<Username>
{
    public void Configure(EntityTypeBuilder<Username> builder)
    {
        builder.ToTable("usernames");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Value)
            .HasMaxLength(100)
            .IsRequired();

        builder.HasIndex(x => x.Value)
            .IsUnique();
    }
}