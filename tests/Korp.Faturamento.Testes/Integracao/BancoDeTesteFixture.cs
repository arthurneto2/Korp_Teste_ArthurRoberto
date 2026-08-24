using Korp.Faturamento.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

/// <summary>
/// Sobe um PostgreSQL real por classe de teste. A SEQUENCE de numeração é um
/// comportamento do banco — provar sua atomicidade contra um fake não provaria
/// nada.
/// </summary>
public sealed class BancoDeTesteFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("faturamento_teste")
        .WithUsername("teste")
        .WithPassword("teste")
        .Build();

    public string StringDeConexao => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var contexto = CriarContexto();
        await contexto.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();

    public FaturamentoDbContext CriarContexto()
    {
        var opcoes = new DbContextOptionsBuilder<FaturamentoDbContext>()
            .UseNpgsql(StringDeConexao)
            .Options;
        return new FaturamentoDbContext(opcoes);
    }
}
