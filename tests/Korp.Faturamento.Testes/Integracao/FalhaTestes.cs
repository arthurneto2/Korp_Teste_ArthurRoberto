using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Korp.Faturamento.Application;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

/// <summary>
/// Requisito obrigatório 2: um microsserviço falha; o sistema se recupera e dá
/// feedback apropriado ao usuário.
///
/// Cada teste ganha uma aplicação própria (IAsyncLifetime, não IClassFixture):
/// o circuit breaker guarda estado no pipeline, e testes que derrubam o Estoque
/// abririam o circuito para os seguintes, tornando o resultado dependente da
/// ordem de execução.
/// </summary>
public class FalhaTestes : IAsyncLifetime
{
    private FabricaDeApiDeTeste _fabrica = null!;

    public async Task InitializeAsync()
    {
        _fabrica = new FabricaDeApiDeTeste();
        await ((IAsyncLifetime)_fabrica).InitializeAsync();
    }

    public async Task DisposeAsync() => await ((IAsyncLifetime)_fabrica).DisposeAsync();

    private void EstoqueRespondeProduto()
    {
        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath(p => p.StartsWith("/produtos/")).UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBodyAsJson(new
            {
                id = Guid.CreateVersion7(), codigo = "PAR-M8",
                descricao = "Parafuso M8", saldo = 100
            }));
    }

    private async Task<NotaResposta> CriarNota(HttpClient cliente) =>
        (await (await cliente.PostAsJsonAsync("/notas",
            new CriarNotaRequisicao([new ItemDeNotaRequisicao(Guid.CreateVersion7(), 2)])))
            .Content.ReadFromJsonAsync<NotaResposta>())!;

    private static HttpRequestMessage Imprimir(Guid notaId)
    {
        var requisicao = new HttpRequestMessage(HttpMethod.Post, $"/notas/{notaId}/imprimir");
        requisicao.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return requisicao;
    }

    [Fact]
    public async Task Estoque_fora_do_ar_deve_responder_503_e_manter_a_nota_aberta()
    {
        _fabrica.EstoqueSimulado.Reset();
        EstoqueRespondeProduto();
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        // Agora o Estoque cai para as reservas.
        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(503));

        var resposta = await cliente.SendAsync(Imprimir(nota.Id));

        resposta.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        var erro = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        erro.GetProperty("codigo").GetString().Should().Be("estoque_indisponivel");
        erro.GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace(
            "o usuário precisa saber o que aconteceu, não só que deu errado");

        var recarregada = await cliente.GetFromJsonAsync<NotaResposta>($"/notas/{nota.Id}");
        recarregada!.Status.Should().Be("Aberta",
            "a nota deve voltar ao estado anterior para o usuário poder tentar de novo");
    }

    [Fact]
    public async Task Apos_o_estoque_voltar_a_mesma_nota_deve_imprimir_normalmente()
    {
        _fabrica.EstoqueSimulado.Reset();
        EstoqueRespondeProduto();
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(503));

        (await cliente.SendAsync(Imprimir(nota.Id))).StatusCode
            .Should().Be(HttpStatusCode.ServiceUnavailable);

        // O Estoque volta.
        _fabrica.EstoqueSimulado.Reset();
        EstoqueRespondeProduto();
        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBodyAsJson(new
            {
                idempotencyKey = "k", notaFiscalId = nota.Id,
                itens = Array.Empty<object>(), reaproveitada = false
            }));

        // Espera o circuit breaker reabrir.
        await Task.Delay(TimeSpan.FromSeconds(16));

        var resposta = await cliente.SendAsync(Imprimir(nota.Id));

        resposta.StatusCode.Should().Be(HttpStatusCode.OK,
            "o sistema se recupera sem intervenção manual");
        (await cliente.GetFromJsonAsync<NotaResposta>($"/notas/{nota.Id}"))!
            .Status.Should().Be("Fechada");
    }

    [Fact]
    public async Task Saldo_insuficiente_deve_responder_422_com_os_numeros_do_conflito()
    {
        _fabrica.EstoqueSimulado.Reset();
        EstoqueRespondeProduto();
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(422).WithBodyAsJson(new
            {
                codigo = "saldo_insuficiente",
                detail = "Saldo insuficiente para o produto PAR-M8: disponível 1, solicitado 2.",
                disponivel = 1, solicitado = 2
            }));

        var resposta = await cliente.SendAsync(Imprimir(nota.Id));

        resposta.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var erro = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        erro.GetProperty("codigo").GetString().Should().Be("saldo_insuficiente");
        erro.GetProperty("disponivel").GetInt32().Should().Be(1);

        (await cliente.GetFromJsonAsync<NotaResposta>($"/notas/{nota.Id}"))!
            .Status.Should().Be("Aberta");
    }

    [Fact]
    public async Task Falha_apos_o_debito_deve_disparar_a_compensacao()
    {
        _fabrica.EstoqueSimulado.Reset();
        EstoqueRespondeProduto();
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        // A reserva pode ter sido aplicada antes de o Estoque falhar — o
        // Faturamento não tem como saber, então precisa estornar por garantia.
        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(500));

        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath(p => p.StartsWith("/reservas/")).UsingDelete())
            .RespondWith(Response.Create().WithStatusCode(204));

        await cliente.SendAsync(Imprimir(nota.Id));

        _fabrica.EstoqueSimulado.LogEntries
            .Count(e => e.RequestMessage?.Method == "DELETE")
            .Should().BeGreaterThan(0, "a compensação precisa ser tentada");
    }

    [Fact]
    public async Task Timeout_do_estoque_deve_ser_tratado_como_indisponibilidade()
    {
        _fabrica.EstoqueSimulado.Reset();
        EstoqueRespondeProduto();
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200)
                .WithDelay(TimeSpan.FromSeconds(10)));   // maior que o timeout de 5s

        var resposta = await cliente.SendAsync(Imprimir(nota.Id));

        resposta.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await cliente.GetFromJsonAsync<NotaResposta>($"/notas/{nota.Id}"))!
            .Status.Should().Be("Aberta");
    }
}
