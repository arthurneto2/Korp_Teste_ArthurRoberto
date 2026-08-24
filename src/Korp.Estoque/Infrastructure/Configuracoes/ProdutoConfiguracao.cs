using Korp.Estoque.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Korp.Estoque.Infrastructure.Configuracoes;

public sealed class ProdutoConfiguracao : IEntityTypeConfiguration<Produto>
{
    public void Configure(EntityTypeBuilder<Produto> builder)
    {
        builder.ToTable("produtos", t => t.HasCheckConstraint(
            "ck_produtos_saldo_nao_negativo", "saldo >= 0"));

        builder.HasKey(p => p.Id);
        builder.Property(p => p.Codigo).HasMaxLength(50).IsRequired();
        builder.Property(p => p.Descricao).HasMaxLength(200).IsRequired();
        builder.Property(p => p.Saldo).IsRequired();

        builder.HasIndex(p => p.Codigo).IsUnique().HasDatabaseName("ix_produtos_codigo");

        // Requisito opcional (a): a coluna de sistema xmin do PostgreSQL vira
        // token de concorrência otimista, sem coluna extra na tabela. O Npgsql
        // removeu o atalho UseXminAsConcurrencyToken() na versão 10; esta é a
        // forma atual de declarar o mesmo comportamento.
        builder.Property<uint>("xmin").HasColumnName("xmin").IsRowVersion();
    }
}
