using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Korp.Estoque.Application;
using Xunit;

namespace Korp.Estoque.Testes.Api;

/// <summary>
/// Requisito opcional (a) do enunciado: produto com saldo 1 sendo utilizado
/// simultaneamente por duas notas.
/// </summary>
public class ConcorrenciaTestes(FabricaDeApiDeTeste fabrica) : IClassFixture<FabricaDeApiDeTeste>
{
    private static HttpRequestMessage Reserva(Guid produtoId, int quantidade)
    {
        var requisicao = new HttpRequestMessage(HttpMethod.Post, "/reservas")
        {
            Content = JsonContent.Create(new ReservaRequisicao(
                Guid.CreateVersion7(), [new ItemDeReservaRequisicao(produtoId, quantidade)]))
        };
        requisicao.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        return requisicao;
    }

    [Fact]
    public async Task Duas_notas_disputando_saldo_1_apenas_uma_pode_vencer()
    {
        var cliente = fabrica.CreateClient();
        var codigo = $"C{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var produto = (await (await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(codigo, "Item disputado", 1)))
            .Content.ReadFromJsonAsync<ProdutoResposta>())!;

        // Clientes distintos: conexões distintas, transações realmente paralelas.
        var primeiro = fabrica.CreateClient();
        var segundo = fabrica.CreateClient();

        var respostas = await Task.WhenAll(
            primeiro.SendAsync(Reserva(produto.Id, 1)),
            segundo.SendAsync(Reserva(produto.Id, 1)));

        respostas.Count(r => r.StatusCode == HttpStatusCode.OK)
            .Should().Be(1, "exatamente uma nota pode consumir a única unidade");
        respostas.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity)
            .Should().Be(1, "a outra deve receber saldo insuficiente, com erro claro");

        var final = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{produto.Id}");
        final!.Saldo.Should().Be(0, "o saldo jamais pode ficar negativo");
    }

    [Fact]
    public async Task Dez_requisicoes_paralelas_sobre_saldo_5_devem_debitar_exatamente_5()
    {
        var cliente = fabrica.CreateClient();
        var codigo = $"C{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var produto = (await (await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(codigo, "Item concorrido", 5)))
            .Content.ReadFromJsonAsync<ProdutoResposta>())!;

        var tarefas = Enumerable.Range(0, 10)
            .Select(_ => fabrica.CreateClient().SendAsync(Reserva(produto.Id, 1)))
            .ToArray();
        var respostas = await Task.WhenAll(tarefas);

        respostas.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(5);

        var final = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{produto.Id}");
        final!.Saldo.Should().Be(0);
    }
}
