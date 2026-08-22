using Korp.Estoque.Domain;
using Microsoft.EntityFrameworkCore;

namespace Korp.Estoque.Infrastructure;

public sealed class EstoqueDbContext(DbContextOptions<EstoqueDbContext> opcoes)
    : DbContext(opcoes)
{
    public DbSet<Produto> Produtos => Set<Produto>();
    public DbSet<MovimentacaoEstoque> Movimentacoes => Set<MovimentacaoEstoque>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EstoqueDbContext).Assembly);

        // Identificadores em snake_case, padrão do PostgreSQL.
        foreach (var propriedade in modelBuilder.Model.GetEntityTypes()
                     .SelectMany(e => e.GetProperties()))
        {
            propriedade.SetColumnName(ParaSnakeCase(propriedade.Name));
        }
    }

    private static string ParaSnakeCase(string nome) =>
        string.Concat(nome.Select((c, i) =>
            i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));
}
