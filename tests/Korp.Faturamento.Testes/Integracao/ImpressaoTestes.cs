using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Korp.Faturamento.Application;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

public class ImpressaoTestes : IClassFixture<FabricaDeApiDeTeste>
{
    private readonly FabricaDeApiDeTeste _fabrica;

    public ImpressaoTestes(FabricaDeApiDeTeste fabrica)
    {
        _fabrica = fabrica;
        ConfigurarEstoqueQueSempreAceita();
    }

    private void ConfigurarEstoqueQueSempreAceita()
    {
        _fabrica.EstoqueSimulado.Reset();
        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath(p => p.StartsWith("/produtos/")).UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBodyAsJson(new
            {
                id = Guid.CreateVersion7(), codigo = "PAR-M8",
                descricao = "Parafuso M8", saldo = 100
            }));

        _fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath("/reservas").UsingPost())
            .RespondWith(Response.Create().WithStatusCode(200).WithBodyAsJson(new
            {
                idempotencyKey = "k", notaFiscalId = Guid.CreateVersion7(),
                itens = Array.Empty<object>(), reaproveitada = false
            }));
    }

    private async Task<NotaResposta> CriarNota(HttpClient cliente) =>
        (await (await cliente.PostAsJsonAsync("/notas",
            new CriarNotaRequisicao([new ItemDeNotaRequisicao(Guid.CreateVersion7(), 2)])))
            .Content.ReadFromJsonAsync<NotaResposta>())!;

    private static HttpRequestMessage Imprimir(Guid notaId, string chave)
    {
        var requisicao = new HttpRequestMessage(HttpMethod.Post, $"/notas/{notaId}/imprimir");
        requisicao.Headers.Add("Idempotency-Key", chave);
        return requisicao;
    }

    [Fact]
    public async Task Impressao_bem_sucedida_deve_fechar_a_nota()
    {
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        var resposta = await cliente.SendAsync(Imprimir(nota.Id, Guid.NewGuid().ToString()));

        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        var resultado = await resposta.Content.ReadFromJsonAsync<ImpressaoResposta>();
        resultado!.Status.Should().Be("Fechada");
        resultado.Reaproveitada.Should().BeFalse();

        var recarregada = await cliente.GetFromJsonAsync<NotaResposta>($"/notas/{nota.Id}");
        recarregada!.Status.Should().Be("Fechada");
        recarregada.ImpressaEm.Should().NotBeNull();
    }

    [Fact]
    public async Task Impressao_sem_idempotency_key_deve_responder_400()
    {
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        var resposta = await cliente.PostAsync($"/notas/{nota.Id}/imprimir", null);

        resposta.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Nota_ja_fechada_nao_pode_ser_impressa_novamente()
    {
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);
        await cliente.SendAsync(Imprimir(nota.Id, Guid.NewGuid().ToString()));

        // Chave DIFERENTE: não é retentativa, é uma nova tentativa de imprimir.
        var resposta = await cliente.SendAsync(Imprimir(nota.Id, Guid.NewGuid().ToString()));

        resposta.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Mesma_chave_duas_vezes_deve_devolver_a_resposta_original()
    {
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);
        var chave = Guid.NewGuid().ToString();
        _fabrica.EstoqueSimulado.ResetLogEntries();

        var primeira = await cliente.SendAsync(Imprimir(nota.Id, chave));
        var segunda = await cliente.SendAsync(Imprimir(nota.Id, chave));

        primeira.StatusCode.Should().Be(HttpStatusCode.OK);
        segunda.StatusCode.Should().Be(HttpStatusCode.OK);

        (await primeira.Content.ReadFromJsonAsync<ImpressaoResposta>())!
            .Reaproveitada.Should().BeFalse();
        (await segunda.Content.ReadFromJsonAsync<ImpressaoResposta>())!
            .Reaproveitada.Should().BeTrue();

        // O ponto que importa: o Estoque foi chamado UMA vez.
        _fabrica.EstoqueSimulado.LogEntries
            .Count(e => e.RequestMessage?.Path == "/reservas" && e.RequestMessage?.Method == "POST")
            .Should().Be(1, "a segunda requisição é uma retentativa, não um novo débito");
    }

    [Fact]
    public async Task Duplo_clique_simultaneo_deve_debitar_uma_unica_vez()
    {
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);
        var chave = Guid.NewGuid().ToString();
        _fabrica.EstoqueSimulado.ResetLogEntries();

        var respostas = await Task.WhenAll(
            _fabrica.CreateClient().SendAsync(Imprimir(nota.Id, chave)),
            _fabrica.CreateClient().SendAsync(Imprimir(nota.Id, chave)));

        respostas.Should().Contain(r => r.StatusCode == HttpStatusCode.OK);
        _fabrica.EstoqueSimulado.LogEntries
            .Count(e => e.RequestMessage?.Path == "/reservas" && e.RequestMessage?.Method == "POST")
            .Should().BeLessThanOrEqualTo(1);
    }
}
