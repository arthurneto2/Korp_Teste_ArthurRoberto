using Korp.Faturamento.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using WireMock.Server;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

/// <summary>
/// Sobe o Faturamento contra um Postgres real e um Estoque simulado por
/// WireMock. O mock é o que permite provar o requisito obrigatório 2: podemos
/// fazer o Estoque cair, demorar ou recusar, sob controle do teste.
/// </summary>
public sealed class FabricaDeApiDeTeste : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("faturamento_api_teste")
        .WithUsername("teste")
        .WithPassword("teste")
        .Build();

    // Iniciado no campo: ConfigureWebHost roda no primeiro acesso a Services e
    // já precisa da URL do mock.
    public WireMockServer EstoqueSimulado { get; } = WireMockServer.Start();

    // Implementação explícita: WebApplicationFactory já expõe um DisposeAsync
    // próprio, e o membro de mesmo nome do IAsyncLifetime colidiria com ele.
    async Task IAsyncLifetime.InitializeAsync()
    {
        await _container.StartAsync();
        using var escopo = Services.CreateScope();
        var contexto = escopo.ServiceProvider.GetRequiredService<FaturamentoDbContext>();
        await contexto.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        EstoqueSimulado.Stop();
        await _container.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Faturamento", _container.GetConnectionString());
        builder.UseSetting("Servicos:Estoque", EstoqueSimulado.Url!);
        builder.UseEnvironment("Testing");
    }
}
