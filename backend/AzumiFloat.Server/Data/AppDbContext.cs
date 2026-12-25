using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AzumiFloat.Server.Data;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<RefreshTokenEntity> RefreshTokens => Set<RefreshTokenEntity>();
    public DbSet<DeviceEntity> Devices => Set<DeviceEntity>();
    public DbSet<TaskEntity> Tasks => Set<TaskEntity>();
    public DbSet<TagEntity> Tags => Set<TagEntity>();
    public DbSet<TaskTagEntity> TaskTags => Set<TaskTagEntity>();
    public DbSet<UserSettingsEntity> UserSettings => Set<UserSettingsEntity>();
    public DbSet<SyncChangeEntity> SyncChanges => Set<SyncChangeEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<UserEntity>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Username).IsUnique();
        });

        modelBuilder.Entity<RefreshTokenEntity>(e =>
        {
            e.ToTable("refresh_tokens");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<DeviceEntity>(e =>
        {
            e.ToTable("devices");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.DeviceId }).IsUnique();
        });

        modelBuilder.Entity<TaskEntity>(e =>
        {
            e.ToTable("tasks");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.CompletedAtUtc, x.DeletedAtUtc });
            e.HasIndex(x => new { x.UserId, x.UpdatedAtUtc });
        });

        modelBuilder.Entity<TagEntity>(e =>
        {
            e.ToTable("tags");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.DeletedAtUtc });
        });

        modelBuilder.Entity<TaskTagEntity>(e =>
        {
            e.ToTable("task_tags");
            e.HasKey(x => new { x.TaskId, x.TagId });
            e.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<UserSettingsEntity>(e =>
        {
            e.ToTable("user_settings");
            e.HasKey(x => x.UserId);
        });

        modelBuilder.Entity<SyncChangeEntity>(e =>
        {
            e.ToTable("sync_changes");
            e.HasKey(x => x.Seq);
            e.Property(x => x.Seq).ValueGeneratedOnAdd();
            e.HasIndex(x => new { x.UserId, x.Seq });
        });

        // SQLite does not support ORDER BY or comparisons natively on DateTimeOffset strings reliably
        // without normalizing to UTC ticks/ISO-8601. Store DateTimeOffset as UTC ticks (long) on SQLite.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            var dtoConverter = new ValueConverter<DateTimeOffset, long>(
                v => v.ToUniversalTime().Ticks,
                v => new DateTimeOffset(v, TimeSpan.Zero));

            var nullableDtoConverter = new ValueConverter<DateTimeOffset?, long?>(
                v => v.HasValue ? v.Value.ToUniversalTime().Ticks : null,
                v => v.HasValue ? new DateTimeOffset(v.Value, TimeSpan.Zero) : null);

            foreach (var entityType in modelBuilder.Model.GetEntityTypes())
            {
                foreach (var property in entityType.GetProperties())
                {
                    if (property.ClrType == typeof(DateTimeOffset))
                    {
                        property.SetValueConverter(dtoConverter);
                    }
                    else if (property.ClrType == typeof(DateTimeOffset?))
                    {
                        property.SetValueConverter(nullableDtoConverter);
                    }
                }
            }
        }
    }
}
