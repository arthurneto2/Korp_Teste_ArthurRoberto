using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Korp.Estoque.Application;
using Xunit;

namespace Korp.Estoque.Testes.Api;

public class CompensacaoTestes(FabricaDeApiDeTeste fabrica) : IClassFixture<FabricaDeApiDeTeste>
{
    private async Task<(HttpClient cliente, ProdutoResposta produto, string chave)> Cenario(int saldo, int reservar)
    {
        var cliente = fabrica.CreateClient();
        var codigo = $"K{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var produto = (await (await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(codigo, "Item compensável", saldo)))
            .Content.ReadFromJsonAsync<ProdutoResposta>())!;

        var chave = Guid.NewGuid().ToString();
        var requisicao = new HttpRequestMessage(HttpMethod.Post, "/reservas")
        {
            Content = JsonContent.Create(new ReservaRequisicao(
                Guid.CreateVersion7(), [new ItemDeReservaRequisicao(produto.Id, reservar)]))
        };
        requisicao.Headers.Add("Idempotency-Key", chave);
        await cliente.SendAsync(requisicao);

        return (cliente, produto, chave);
    }

    [Fact]
    public async Task Cancelar_deve_devolver_o_saldo_reservado()
    {
        var (cliente, produto, chave) = await Cenario(saldo: 10, reservar: 4);

        var resposta = await cliente.DeleteAsync($"/reservas/{chave}");

        resposta.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var final = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{produto.Id}");
        final!.Saldo.Should().Be(10);
    }

    [Fact]
    public async Task Cancelar_duas_vezes_deve_devolver_o_saldo_uma_unica_vez()
    {
        var (cliente, produto, chave) = await Cenario(saldo: 10, reservar: 4);

        await cliente.DeleteAsync($"/reservas/{chave}");
        var segunda = await cliente.DeleteAsync($"/reservas/{chave}");

        segunda.StatusCode.Should().Be(HttpStatusCode.NoContent);
        var final = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{produto.Id}");
        final!.Saldo.Should().Be(10, "o estorno também é idempotente");
    }

    [Fact]
    public async Task Cancelar_reserva_inexistente_deve_responder_204()
    {
        var cliente = fabrica.CreateClient();

        var resposta = await cliente.DeleteAsync($"/reservas/{Guid.NewGuid()}");

        resposta.StatusCode.Should().Be(HttpStatusCode.NoContent,
            "compensar algo que não existe já está no estado desejado");
    }
}
