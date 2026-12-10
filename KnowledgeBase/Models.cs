using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace KnowledgeBase;

public static class ApplicationInfo
{
    public const string Version = "1.0.0";
}

public sealed class SiteOptions
{
    public string SiteName { get; set; } = "Fieldnotes";
    public bool ShowDashboardStatistics { get; set; } = true;
}

public sealed class Note
{
    public int Id { get; set; }
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(10000)] public string Content { get; set; } = "";
    [MaxLength(60)] public string Category { get; set; } = "";
    [MaxLength(100)] public string? ImagePath { get; set; }
    public DateTime CreatedUtc { get; set; }
    [ConcurrencyCheck] public DateTime UpdatedUtc { get; set; }
}

[Index(nameof(UserName), IsUnique = true)]
public sealed class Account
{
    public int Id { get; set; }
    public string UserName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "User";
}

public sealed class KnowledgeDb(DbContextOptions<KnowledgeDb> options) : DbContext(options)
{
    public DbSet<Note> Notes => Set<Note>();
    public DbSet<Account> Accounts => Set<Account>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var utc = new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
            value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        model.Entity<Note>().Property(note => note.CreatedUtc).HasConversion(utc);
        model.Entity<Note>().Property(note => note.UpdatedUtc).HasConversion(utc);
    }
}

public static class SeedData
{
    public static async Task InitializeAsync(IServiceProvider services)
    {
        var db = services.GetRequiredService<KnowledgeDb>();
        await db.Database.EnsureCreatedAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await db.Accounts.AnyAsync())
        {
            var hasher = services.GetRequiredService<IPasswordHasher<Account>>();
            foreach (var (name, password, role) in new[]
            {
                ("reader", "NotebookDemo!26", "User"),
                ("admin", "AdminNotebook!26", "Administrator")
            })
            {
                var account = new Account { UserName = name, Role = role };
                account.PasswordHash = hasher.HashPassword(account, password);
                db.Accounts.Add(account);
            }

            var entries = new[]
            {
                ("Inspect a slow SQLite query", "Databases", "Run EXPLAIN QUERY PLAN on the SELECT statement. Look for scans over large tables and check whether an index covers the filter columns."),
                ("Keep commits focused during review", "Git", "Stage related hunks with git add -p. Review git diff --cached before committing and include the reason for the change in the commit body."),
                ("Check an API with PowerShell", "Web APIs", "Use Invoke-RestMethod for JSON responses. When diagnosing failures, check the HTTP status, content type, and response body separately."),
                ("Trace a Razor form submission", "ASP.NET Core", "Confirm that input names match the bound model properties. Inspect ModelState before saving, and return the same view when validation fails.")
            };
            for (var index = 0; index < entries.Length; index++)
            {
                var (title, category, content) = entries[index];
                var timestamp = DateTime.UtcNow.AddDays(-index);
                db.Notes.Add(new Note
                {
                    Title = title, Category = category, Content = content,
                    CreatedUtc = timestamp, UpdatedUtc = timestamp
                });
            }
            await db.SaveChangesAsync();
        }
        await transaction.CommitAsync();
    }
}

public sealed class NoteInput
{
    [Required, StringLength(120)] public string Title { get; set; } = "";
    [Required, StringLength(60)] public string Category { get; set; } = "";
    [Required, StringLength(10000)] public string Content { get; set; } = "";
    [Display(Name = "Image attachment")] public IFormFile? Image { get; set; }
    [Display(Name = "Remove current image")] public bool RemoveImage { get; set; }
    public long? Revision { get; set; }
}

public sealed record NoteList(IReadOnlyList<Note> Notes, IReadOnlyList<string> Categories, string? Query, string? Category);

public sealed class LoginInput
{
    [Required, StringLength(64)] public string UserName { get; set; } = "";
    [Required, StringLength(128), DataType(DataType.Password)] public string Password { get; set; } = "";
    public string? ReturnUrl { get; set; }
}
