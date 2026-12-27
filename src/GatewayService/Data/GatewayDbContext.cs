using Microsoft.EntityFrameworkCore;
using System.Data;

namespace GatewayService.Data
{
    public class GatewayDbContext(DbContextOptions<GatewayDbContext> options) : DbContext(options)
    {
        public DbSet<IntakeRequest> IntakeRequests { get; set; }

        public DbSet<OutboxMessage> OutboxMessages { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<OutboxMessage>(builder =>
            {
                builder.HasKey(x => x.Id);

                builder.HasIndex(x => x.CreatedAtUtc)
                    .HasFilter("\"ProcessedAtUtc\" IS NULL");
            });

            modelBuilder.Entity<IntakeRequest>(builder =>
            {
                builder.HasKey(x => x.Id);
                builder.Property(x => x.IdempotencyKey).HasMaxLength(128);

                builder.HasIndex(x => x.IdempotencyKey)
                    .IsUnique()
                    .HasFilter("\"IdempotencyKey\" IS NOT NULL");

                builder.Property(x => x.Text).IsRequired();
                builder.Property(x => x.Status).HasConversion<string>().HasMaxLength(32); // В БД будет читаемый текст вместо цифр 0, 1, 2
                builder.Property(x => x.Category).HasMaxLength(64);

                builder.HasIndex(x => new { x.Status, x.CreatedAtUtc });
            });
        }
    }
}