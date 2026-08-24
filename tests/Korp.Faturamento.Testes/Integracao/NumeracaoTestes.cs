using FluentAssertions;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

public class NumeracaoTestes(BancoDeTesteFixture fixture) : IClassFixture<BancoDeTesteFixture>
{
    [Fact]
    public async Task Numeros_devem_ser_estritamente_crescentes()
    {
        await using var contexto = fixture.CriarContexto();

        var primeiro = await contexto.ProximoNumeroDeNota(CancellationToken.None);
        var segundo = await contexto.ProximoNumeroDeNota(CancellationToken.None);

        segundo.Should().BeGreaterThan(primeiro);
    }

    [Fact]
    public async Task Cem_leituras_paralelas_nao_podem_repetir_numero()
    {
        // Esta é a razão de usar SEQUENCE em vez de MAX(numero) + 1:
        // sob paralelismo, MAX+1 repete.
        var tarefas = Enumerable.Range(0, 100).Select(async _ =>
        {
            await using var contexto = fixture.CriarContexto();
            return await contexto.ProximoNumeroDeNota(CancellationToken.None);
        });

        var numeros = await Task.WhenAll(tarefas);

        numeros.Distinct().Should().HaveCount(100, "a SEQUENCE é atômica");
    }
}
