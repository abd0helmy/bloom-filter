using IsUsernameTakenBloom.Filters;
using IsUsernameTakenBloom.Persistence;
using IsUsernameTakenBloom.Persistence.Repositories;
using IsUsernameTakenBloom.Services;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Persistence
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("DefaultConnection")
    ));

builder.Services.AddScoped<UsernameRepository>();

// Business Logic
builder.Services.AddScoped<UsernameService>();

// Bloom Filter
builder.Services.AddSingleton<BloomFilter>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();

    var usernameService = scope.ServiceProvider.GetRequiredService<UsernameService>();
    await usernameService.InitializeAsync();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapControllers();

app.Run();