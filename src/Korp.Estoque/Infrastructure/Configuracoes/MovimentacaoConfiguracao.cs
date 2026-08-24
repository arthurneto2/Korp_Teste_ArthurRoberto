using Korp.Estoque.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Korp.Estoque.Infrastructure.Configuracoes;

public sealed class MovimentacaoConfiguracao : IEntityTypeConfiguration<MovimentacaoEstoque>
{
    public void Configure(EntityTypeBuilder<MovimentacaoEstoque> builder)
    {
        builder.ToTable("movimentacoes_estoque");

        builder.HasKey(m => m.Id);
        builder.Property(m => m.IdempotencyKey).HasMaxLength(100).IsRequired();
        builder.Property(m => m.Tipo).HasConversion<int>().IsRequired();

        // Requisito opcional (c): a garantia de idempotência é do banco.
        // Composto porque um pedido gera uma movimentação POR PRODUTO — a
        // unicidade é da dupla (chave, produto), não da chave sozinha.
        builder.HasIndex(m => new { m.IdempotencyKey, m.ProdutoId })
               .IsUnique()
               .HasDatabaseName("ix_movimentacoes_idempotency_key");

        builder.HasIndex(m => m.NotaFiscalId).HasDatabaseName("ix_movimentacoes_nota_fiscal_id");
    }
}
