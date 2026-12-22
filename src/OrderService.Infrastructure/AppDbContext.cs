using Microsoft.EntityFrameworkCore;
using OrderService.Domain;
using OrderService.Domain.Entities;

namespace OrderService.Infrastructure
{
    public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {
        public DbSet<Order> Orders { get; set; }

        public DbSet<OutboxMessage> OutboxMessages { get; set; }

        public DbSet<IdempotencyKey> IdempotencyKeys { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(OrdersConfiguration).Assembly);
            modelBuilder.Entity<OutboxMessage>().HasIndex(x => x.CreatedAtUtc).HasFilter("\"ProcessedAtUtc\" IS NULL");
        }
    }
}