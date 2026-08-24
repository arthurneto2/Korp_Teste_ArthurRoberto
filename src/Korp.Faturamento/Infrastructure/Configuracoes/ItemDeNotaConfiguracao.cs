using Korp.Faturamento.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Korp.Faturamento.Infrastructure.Configuracoes;

public sealed class ItemDeNotaConfiguracao : IEntityTypeConfiguration<ItemDeNota>
{
    public void Configure(EntityTypeBuilder<ItemDeNota> builder)
    {
        builder.ToTable("itens_nota");
        builder.HasKey(i => i.Id);

        builder.Property(i => i.ProdutoCodigo).HasMaxLength(50).IsRequired();
        builder.Property(i => i.ProdutoDescricao).HasMaxLength(200).IsRequired();
        builder.Property(i => i.Quantidade).IsRequired();

        builder.HasIndex(i => new { i.NotaFiscalId, i.ProdutoId })
               .IsUnique()
               .HasDatabaseName("ix_itens_nota_produto");
    }
}
