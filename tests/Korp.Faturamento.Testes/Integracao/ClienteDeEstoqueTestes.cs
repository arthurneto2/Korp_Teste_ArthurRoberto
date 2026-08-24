using FluentAssertions;
using Korp.Faturamento.Application;
using Korp.Faturamento.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

/// <summary>
/// Exercita o cliente com o registro real de produção (retry, circuit breaker
/// e timeout), mas com um provider próprio por teste: o circuit breaker guarda
/// estado no pipeline, e o teste que derruba o Estoque abriria o circuito para
/// os testes seguintes.
/// </summary>
public class ClienteDeEstoqueTestes : IDisposable
{
    private readonly WireMockServer _estoqueSimulado = WireMockServer.Start();

    private WireMockServer EstoqueSimulado => _estoqueSimulado;

    private ClienteDeEstoque Cliente()
    {
        var configuracao = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Servicos:Estoque"] = _estoqueSimulado.Url!
            })
            .Build();

        var servicos = new ServiceCollection();
        servicos.AddLogging();
        servicos.AddHttpContextAccessor();
        servicos.AddClienteDeEstoque(configuracao);

        return servicos.BuildServiceProvider().GetRequiredService<ClienteDeEstoque>();
    }

    public void Dispose() => _estoqueSimulado.Stop();

    [Fact]
    public async Task Deve_traduzir_422_do_estoque_em_excecao_de_saldo()
    {
        EstoqueSimulado.Reset();
        EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(422).WithBodyAsJson(new
            {
                codigo = "saldo_insuficiente",
                detail = "Saldo insuficiente para o produto PAR-M8.",
                disponivel = 1,
                solicitado = 5
            }));

        var acao = async () => await Cliente().Reservar(
            Guid.NewGuid().ToString(),
            new ReservaRequisicao(Guid.CreateVersion7(),
                [new ItemDeReservaRequisicao(Guid.CreateVersion7(), 5)]),
            CancellationToken.None);

        await acao.Should().ThrowAsync<SaldoInsuficienteNoEstoqueException>();
    }

    [Fact]
    public async Task Deve_traduzir_500_persistente_em_estoque_indisponivel()
    {
        EstoqueSimulado.Reset();
        EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(500));

        var acao = async () => await Cliente().Reservar(
            Guid.NewGuid().ToString(),
            new ReservaRequisicao(Guid.CreateVersion7(),
                [new ItemDeReservaRequisicao(Guid.CreateVersion7(), 1)]),
            CancellationToken.None);

        await acao.Should().ThrowAsync<EstoqueIndisponivelException>();
    }

    [Fact]
    public async Task Deve_retentar_falha_transitoria_e_ter_sucesso_na_segunda_tentativa()
    {
        EstoqueSimulado.Reset();
        var notaId = Guid.CreateVersion7();
        var produtoId = Guid.CreateVersion7();

        // Cenário: a primeira chamada falha com 503, a segunda funciona.
        EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .InScenario("retry")
            .WillSetStateTo("segunda")
            .RespondWith(Response.Create().WithStatusCode(503));

        EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .InScenario("retry")
            .WhenStateIs("segunda")
            .RespondWith(Response.Create().WithStatusCode(200).WithBodyAsJson(new
            {
                idempotencyKey = "k",
                notaFiscalId = notaId,
                itens = new[] { new { produtoId, codigo = "PAR-M8", quantidade = 1, saldoResultante = 9 } },
                reaproveitada = false
            }));

        var resposta = await Cliente().Reservar(
            "k", new ReservaRequisicao(notaId, [new ItemDeReservaRequisicao(produtoId, 1)]),
            CancellationToken.None);

        resposta.Itens.Single().SaldoResultante.Should().Be(9);
    }

    [Fact]
    public async Task Nao_deve_retentar_erro_de_negocio()
    {
        EstoqueSimulado.Reset();
        EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(422).WithBodyAsJson(new
            {
                codigo = "saldo_insuficiente", disponivel = 0, solicitado = 1
            }));

        var acao = async () => await Cliente().Reservar(
            Guid.NewGuid().ToString(),
            new ReservaRequisicao(Guid.CreateVersion7(),
                [new ItemDeReservaRequisicao(Guid.CreateVersion7(), 1)]),
            CancellationToken.None);

        await acao.Should().ThrowAsync<SaldoInsuficienteNoEstoqueException>();

        EstoqueSimulado.LogEntries.Count(e =>
            e.RequestMessage?.Path == "/reservas")
            .Should().Be(1, "erro de negócio não é retentável — retentar não muda o resultado");
    }
}
