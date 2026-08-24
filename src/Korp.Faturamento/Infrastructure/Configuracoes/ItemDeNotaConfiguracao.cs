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

        // O id vem do domínio (Guid v7), não do banco. Sem isto o EF assume
        // chave gerada pelo store e trata um item novo, adicionado a uma nota
        // já rastreada, como UPDATE de linha inexistente.
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.ProdutoCodigo).HasMaxLength(50).IsRequired();
        builder.Property(i => i.ProdutoDescricao).HasMaxLength(200).IsRequired();
        builder.Property(i => i.Quantidade).IsRequired();

        builder.HasIndex(i => new { i.NotaFiscalId, i.ProdutoId })
               .IsUnique()
               .HasDatabaseName("ix_itens_nota_produto");
    }
}
