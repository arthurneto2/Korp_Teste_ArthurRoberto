using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Korp.Estoque.Application;
using Xunit;

namespace Korp.Estoque.Testes.Api;

public class ProdutoEndpointTestes(FabricaDeApiDeTeste fabrica) : IClassFixture<FabricaDeApiDeTeste>
{
    private static string CodigoUnico() => $"P{Guid.NewGuid():N}"[..10].ToUpperInvariant();

    [Fact]
    public async Task Deve_criar_produto_e_devolver_201_com_location()
    {
        var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(CodigoUnico(), "Parafuso M8", 10));

        resposta.StatusCode.Should().Be(HttpStatusCode.Created);
        resposta.Headers.Location.Should().NotBeNull();

        var criado = await resposta.Content.ReadFromJsonAsync<ProdutoResposta>();
        criado!.Saldo.Should().Be(10);
    }

    [Fact]
    public async Task Codigo_duplicado_deve_responder_409()
    {
        var cliente = fabrica.CreateClient();
        var codigo = CodigoUnico();
        await cliente.PostAsJsonAsync("/produtos", new CriarProdutoRequisicao(codigo, "Primeiro", 1));

        var resposta = await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(codigo, "Segundo", 1));

        resposta.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var corpo = await resposta.Content.ReadFromJsonAsync<JsonElement>();
        corpo.GetProperty("codigo").GetString().Should().Be("codigo_duplicado");
    }

    [Fact]
    public async Task Saldo_negativo_deve_responder_400_de_validacao()
    {
        var cliente = fabrica.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(CodigoUnico(), "Parafuso", -5));

        resposta.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deve_listar_com_busca_por_descricao()
    {
        var cliente = fabrica.CreateClient();
        var descricao = $"Arruela {Guid.NewGuid():N}"[..20];
        await cliente.PostAsJsonAsync("/produtos", new CriarProdutoRequisicao(CodigoUnico(), descricao, 5));

        var resposta = await cliente.GetFromJsonAsync<PaginaDe<ProdutoResposta>>(
            $"/produtos?busca={Uri.EscapeDataString(descricao[..10])}");

        resposta!.Itens.Should().ContainSingle(p => p.Descricao == descricao);
    }

    [Fact]
    public async Task Deve_atualizar_a_descricao()
    {
        var cliente = fabrica.CreateClient();
        var criado = await (await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(CodigoUnico(), "Antiga", 1)))
            .Content.ReadFromJsonAsync<ProdutoResposta>();

        var resposta = await cliente.PutAsJsonAsync($"/produtos/{criado!.Id}",
            new AtualizarProdutoRequisicao("Nova descrição"));

        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        var atualizado = await resposta.Content.ReadFromJsonAsync<ProdutoResposta>();
        atualizado!.Descricao.Should().Be("Nova descrição");
    }

    [Fact]
    public async Task Deve_excluir_e_depois_responder_404()
    {
        var cliente = fabrica.CreateClient();
        var criado = await (await cliente.PostAsJsonAsync("/produtos",
            new CriarProdutoRequisicao(CodigoUnico(), "Temporário", 1)))
            .Content.ReadFromJsonAsync<ProdutoResposta>();

        (await cliente.DeleteAsync($"/produtos/{criado!.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);
        (await cliente.GetAsync($"/produtos/{criado.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NotFound);
    }
}
