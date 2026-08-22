using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Korp.Estoque.Infrastructure;

/// Usada apenas pelo dotnet-ef em tempo de design. Nunca em runtime.
public sealed class FabricaDeContextoEmDesign : IDesignTimeDbContextFactory<EstoqueDbContext>
{
    public EstoqueDbContext CreateDbContext(string[] args)
    {
        var opcoes = new DbContextOptionsBuilder<EstoqueDbContext>()
            .UseNpgsql("Host=localhost;Port=5433;Database=estoque;Username=korp;Password=korp")
            .Options;
        return new EstoqueDbContext(opcoes);
    }
}
