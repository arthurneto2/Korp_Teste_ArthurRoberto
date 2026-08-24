using Korp.Faturamento.Domain;
using Microsoft.EntityFrameworkCore;

namespace Korp.Faturamento.Infrastructure;

public sealed class FaturamentoDbContext(DbContextOptions<FaturamentoDbContext> opcoes)
    : DbContext(opcoes)
{
    public const string NomeDaSequencia = "seq_numero_nota";

    public DbSet<NotaFiscal> Notas => Set<NotaFiscal>();
    public DbSet<ComandoDeImpressao> Comandos => Set<ComandoDeImpressao>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Numeração sequencial atômica. MAX(numero) + 1 teria race condition
        // sob concorrência — duas notas receberiam o mesmo número.
        modelBuilder.HasSequence<int>(NomeDaSequencia).StartsAt(1).IncrementsBy(1);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FaturamentoDbContext).Assembly);

        foreach (var propriedade in modelBuilder.Model.GetEntityTypes()
                     .SelectMany(e => e.GetProperties()))
        {
            propriedade.SetColumnName(ParaSnakeCase(propriedade.Name));
        }
    }

    public async Task<int> ProximoNumeroDeNota(CancellationToken ct)
    {
        await using var comando = Database.GetDbConnection().CreateCommand();
        comando.CommandText = $"SELECT nextval('{NomeDaSequencia}')";

        if (comando.Connection!.State != System.Data.ConnectionState.Open)
            await Database.OpenConnectionAsync(ct);

        var resultado = await comando.ExecuteScalarAsync(ct);
        return Convert.ToInt32(resultado);
    }

    private static string ParaSnakeCase(string nome) =>
        string.Concat(nome.Select((c, i) =>
            i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
