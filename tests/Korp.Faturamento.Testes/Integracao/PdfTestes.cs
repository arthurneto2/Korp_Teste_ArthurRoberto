using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Korp.Faturamento.Application;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

public class PdfTestes : IClassFixture<FabricaDeApiDeTeste>
{
    private readonly FabricaDeApiDeTeste _fabrica;

    public PdfTestes(FabricaDeApiDeTeste fabrica)
    {
        _fabrica = fabrica;
        fabrica.EstoqueSimulado.Reset();
        fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath(p => p.StartsWith("/produtos/")).UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithBodyAsJson(new
            {
                id = Guid.CreateVersion7(), codigo = "PAR-M8",
                descricao = "Parafuso M8", saldo = 100
            }));
        fabrica.EstoqueSimulado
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

    [Fact]
    public async Task Nota_aberta_nao_deve_gerar_pdf()
    {
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);

        var resposta = await cliente.GetAsync($"/notas/{nota.Id}/pdf");

        resposta.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Nota_fechada_deve_gerar_um_pdf_valido()
    {
        var cliente = _fabrica.CreateClient();
        var nota = await CriarNota(cliente);
        var imprimir = new HttpRequestMessage(HttpMethod.Post, $"/notas/{nota.Id}/imprimir");
        imprimir.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        await cliente.SendAsync(imprimir);

        var resposta = await cliente.GetAsync($"/notas/{nota.Id}/pdf");

        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        resposta.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");

        var bytes = await resposta.Content.ReadAsByteArrayAsync();
        bytes.Should().HaveCountGreaterThan(1000);
        // Todo PDF começa com a assinatura %PDF.
        System.Text.Encoding.ASCII.GetString(bytes[..4]).Should().Be("%PDF");
    }
}
