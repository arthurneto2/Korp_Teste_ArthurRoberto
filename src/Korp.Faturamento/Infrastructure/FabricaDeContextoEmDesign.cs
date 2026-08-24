using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Korp.Faturamento.Infrastructure;

public sealed class FabricaDeContextoEmDesign : IDesignTimeDbContextFactory<FaturamentoDbContext>
{
    public FaturamentoDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<FaturamentoDbContext>()
            .UseNpgsql("Host=localhost;Port=5434;Database=faturamento;Username=korp;Password=korp")
            .Options);
}
