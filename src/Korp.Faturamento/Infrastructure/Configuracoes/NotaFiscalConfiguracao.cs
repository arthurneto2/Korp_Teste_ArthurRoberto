using Korp.Faturamento.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Korp.Faturamento.Infrastructure.Configuracoes;

public sealed class NotaFiscalConfiguracao : IEntityTypeConfiguration<NotaFiscal>
{
    public void Configure(EntityTypeBuilder<NotaFiscal> builder)
    {
        builder.ToTable("notas_fiscais");
        builder.HasKey(n => n.Id);
        builder.Property(n => n.Id).ValueGeneratedNever();

        builder.Property(n => n.Numero).IsRequired();
        builder.Property(n => n.Status).HasConversion<int>().IsRequired();

        builder.HasIndex(n => n.Numero).IsUnique().HasDatabaseName("ix_notas_numero");
        builder.HasIndex(n => n.Status).HasDatabaseName("ix_notas_status");

        // A coleção é encapsulada: o acesso público é IReadOnlyList.
        builder.HasMany(n => n.Itens)
               .WithOne()
               .HasForeignKey(i => i.NotaFiscalId)
               .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(n => n.Itens).HasField("_itens")
               .UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
