using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Korp.Estoque.Testes.Api;

public class ErroTestes(FabricaDeApiDeTeste fabrica) : IClassFixture<FabricaDeApiDeTeste>
{
    [Fact]
    public async Task Health_deve_responder_200()
    {
        var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync("/health");

        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Produto_inexistente_deve_responder_ProblemDetails_404_com_codigo()
    {
        var cliente = fabrica.CreateClient();

        var resposta = await cliente.GetAsync($"/produtos/{Guid.CreateVersion7()}");

        resposta.StatusCode.Should().Be(HttpStatusCode.NotFound);
        resposta.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        corpo.GetProperty("codigo").GetString().Should().Be("recurso_nao_encontrado");
        corpo.GetProperty("status").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task Resposta_deve_ecoar_o_correlation_id_enviado()
    {
        var cliente = fabrica.CreateClient();
        var correlationId = Guid.NewGuid().ToString();
        var requisicao = new HttpRequestMessage(HttpMethod.Get, "/health");
        requisicao.Headers.Add("X-Correlation-Id", correlationId);

        var resposta = await cliente.SendAsync(requisicao);

        resposta.Headers.GetValues("X-Correlation-Id").Should().ContainSingle()
            .Which.Should().Be(correlationId);
    }
}
