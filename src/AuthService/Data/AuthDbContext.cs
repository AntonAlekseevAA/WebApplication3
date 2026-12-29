using Microsoft.EntityFrameworkCore;

namespace AuthService.Data
{
    public sealed class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.UseOpenIddict();
        }
    }
}