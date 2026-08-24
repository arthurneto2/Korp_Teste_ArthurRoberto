using Korp.Estoque.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace Korp.Estoque.Testes.Api;

public sealed class FabricaDeApiDeTeste : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("estoque_api_teste")
        .WithUsername("teste")
        .WithPassword("teste")
        .Build();

    // Implementação explícita: WebApplicationFactory já expõe um DisposeAsync
    // próprio, e o membro de mesmo nome do IAsyncLifetime colidiria com ele.
    async Task IAsyncLifetime.InitializeAsync()
    {
        await _container.StartAsync();
        using var escopo = Services.CreateScope();
        var contexto = escopo.ServiceProvider.GetRequiredService<EstoqueDbContext>();
        await contexto.Database.MigrateAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await _container.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Estoque", _container.GetConnectionString());
        builder.UseEnvironment("Testing");
    }
}
