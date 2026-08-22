using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Korp.Estoque.Application;
using Xunit;

namespace Korp.Estoque.Testes.Api;

public class ReservaEndpointTestes(FabricaDeApiDeTeste fabrica) : IClassFixture<FabricaDeApiDeTeste>
{
    private async Task<ProdutoResposta> CriarProduto(HttpClient cliente, int saldo)
    {
        var codigo = $"R{Guid.NewGuid():N}"[..10].ToUpperInvariant();
        var resposta = await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(codigo, "Produto de teste", saldo));
        return (await resposta.Content.ReadFromJsonAsync<ProdutoResposta>())!;
    }

    private static HttpRequestMessage Reserva(string chave, ReservaRequisicao corpo)
    {
        var requisicao = new HttpRequestMessage(HttpMethod.Post, "/reservas")
        {
            Content = JsonContent.Create(corpo)
        };
        requisicao.Headers.Add("Idempotency-Key", chave);
        return requisicao;
    }

    [Fact]
    public async Task Deve_debitar_o_saldo_e_devolver_o_resultado()
    {
        var cliente = fabrica.CreateClient();
        var produto = await CriarProduto(cliente, 10);
        var corpo = new ReservaRequisicao(Guid.CreateVersion7(),
            [new ItemDeReservaRequisicao(produto.Id, 2)]);

        var resposta = await cliente.SendAsync(Reserva(Guid.NewGuid().ToString(), corpo));

        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        var reserva = await resposta.Content.ReadFromJsonAsync<ReservaResposta>();
        reserva!.Reaproveitada.Should().BeFalse();
        reserva.Itens.Single().SaldoResultante.Should().Be(8);

        var atualizado = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{produto.Id}");
        atualizado!.Saldo.Should().Be(8);
    }

    [Fact]
    public async Task Requisicao_sem_idempotency_key_deve_responder_400()
    {
        var cliente = fabrica.CreateClient();
        var produto = await CriarProduto(cliente, 5);

        var resposta = await cliente.PostAsJsonAsync("/reservas",
            new ReservaRequisicao(Guid.CreateVersion7(), [new ItemDeReservaRequisicao(produto.Id, 1)]));

        resposta.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        corpo.GetProperty("codigo").GetString().Should().Be("idempotency_key_ausente");
    }

    [Fact]
    public async Task Mesma_chave_duas_vezes_deve_debitar_uma_unica_vez()
    {
        var cliente = fabrica.CreateClient();
        var produto = await CriarProduto(cliente, 10);
        var chave = Guid.NewGuid().ToString();
        var corpo = new ReservaRequisicao(Guid.CreateVersion7(),
            [new ItemDeReservaRequisicao(produto.Id, 3)]);

        var primeira = await cliente.SendAsync(Reserva(chave, corpo));
        var segunda = await cliente.SendAsync(Reserva(chave, corpo));

        primeira.StatusCode.Should().Be(HttpStatusCode.OK);
        segunda.StatusCode.Should().Be(HttpStatusCode.OK);

        (await primeira.Content.ReadFromJsonAsync<ReservaResposta>())!.Reaproveitada.Should().BeFalse();
        (await segunda.Content.ReadFromJsonAsync<ReservaResposta>())!.Reaproveitada.Should().BeTrue();

        var atualizado = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{produto.Id}");
        atualizado!.Saldo.Should().Be(7, "o segundo pedido é uma retentativa, não um novo débito");
    }

    [Fact]
    public async Task Saldo_insuficiente_deve_responder_422_com_os_numeros()
    {
        var cliente = fabrica.CreateClient();
        var produto = await CriarProduto(cliente, 1);
        var corpo = new ReservaRequisicao(Guid.CreateVersion7(),
            [new ItemDeReservaRequisicao(produto.Id, 5)]);

        var resposta = await cliente.SendAsync(Reserva(Guid.NewGuid().ToString(), corpo));

        resposta.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var erro = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        erro.GetProperty("codigo").GetString().Should().Be("saldo_insuficiente");
        erro.GetProperty("disponivel").GetInt32().Should().Be(1);
        erro.GetProperty("solicitado").GetInt32().Should().Be(5);

        var inalterado = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{produto.Id}");
        inalterado!.Saldo.Should().Be(1, "uma reserva recusada não pode alterar saldo nenhum");
    }

    [Fact]
    public async Task Falha_em_um_item_deve_desfazer_o_debito_dos_demais()
    {
        var cliente = fabrica.CreateClient();
        var comSaldo = await CriarProduto(cliente, 10);
        var semSaldo = await CriarProduto(cliente, 1);
        var corpo = new ReservaRequisicao(Guid.CreateVersion7(),
        [
            new ItemDeReservaRequisicao(comSaldo.Id, 2),
            new ItemDeReservaRequisicao(semSaldo.Id, 5)
        ]);

        var resposta = await cliente.SendAsync(Reserva(Guid.NewGuid().ToString(), corpo));

        resposta.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var primeiro = await cliente.GetFromJsonAsync<ProdutoResposta>($"/produtos/{comSaldo.Id}");
        primeiro!.Saldo.Should().Be(10, "a transação é atômica: ou todos os itens, ou nenhum");
    }
}
