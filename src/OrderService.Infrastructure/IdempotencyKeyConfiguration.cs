using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderService.Domain;

namespace OrderService.Infrastructure
{
    public class IdempotencyKeyConfiguration : IEntityTypeConfiguration<IdempotencyKey>
    {
        public void Configure(EntityTypeBuilder<IdempotencyKey> builder)
        {
            builder.HasKey(i => i.Id);

            builder.HasIndex(i => i.Key)
                .IsUnique();

            builder.Property(i => i.Status)
                .IsRequired();

            builder.HasIndex(i => new { i.Key, i.Status });
        }
    }
}