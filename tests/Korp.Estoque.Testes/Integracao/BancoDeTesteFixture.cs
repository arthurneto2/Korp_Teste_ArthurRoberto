using Korp.Estoque.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using Xunit;

namespace Korp.Estoque.Testes.Integracao;

/// <summary>
/// Sobe um PostgreSQL real por classe de teste. Banco em memória não serve
/// aqui: xmin, CHECK constraint e índice UNIQUE são comportamentos do
/// PostgreSQL, e testá-los contra um fake provaria nada.
/// </summary>
public sealed class BancoDeTesteFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("estoque_teste")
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

    public EstoqueDbContext CriarContexto()
    {
        var opcoes = new DbContextOptionsBuilder<EstoqueDbContext>()
            .UseNpgsql(StringDeConexao)
            .Options;
        return new EstoqueDbContext(opcoes);
    }
}
