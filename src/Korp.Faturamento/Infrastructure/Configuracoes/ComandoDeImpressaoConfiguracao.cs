using Korp.Faturamento.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Korp.Faturamento.Infrastructure.Configuracoes;

public sealed class ComandoDeImpressaoConfiguracao : IEntityTypeConfiguration<ComandoDeImpressao>
{
    public void Configure(EntityTypeBuilder<ComandoDeImpressao> builder)
    {
        builder.ToTable("comandos_impressao");

        // A própria chave de idempotência é a PK — a unicidade é estrutural.
        builder.HasKey(c => c.IdempotencyKey);
        builder.Property(c => c.IdempotencyKey).HasMaxLength(100);
        builder.Property(c => c.Status).HasConversion<int>().IsRequired();
        builder.Property(c => c.RespostaJson).HasColumnType("jsonb");

        builder.HasIndex(c => c.NotaFiscalId).HasDatabaseName("ix_comandos_nota_fiscal_id");
    }
}
