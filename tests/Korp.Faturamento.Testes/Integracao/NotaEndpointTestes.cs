using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Korp.Faturamento.Application;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using Xunit;

namespace Korp.Faturamento.Testes.Integracao;

public class NotaEndpointTestes : IClassFixture<FabricaDeApiDeTeste>
{
    private readonly FabricaDeApiDeTeste _fabrica;

    public NotaEndpointTestes(FabricaDeApiDeTeste fabrica)
    {
        _fabrica = fabrica;

        // O snapshot do item vem do Estoque. O mock ecoa o id pedido no path,
        // senão todos os itens colapsariam no mesmo produto.
        fabrica.EstoqueSimulado
            .Given(Request.Create().WithPath(new WildcardMatcher("/produtos/*")).UsingGet())
            .RespondWith(Response.Create()
                .WithStatusCode(200)
                .WithHeader("Content-Type", "application/json")
                .WithBody(requisicao => JsonSerializer.Serialize(new
                {
                    id = requisicao.Path.Split('/').Last(),
                    codigo = "PAR-M8",
                    descricao = "Parafuso M8",
                    saldo = 100
                })));
    }

    private static CriarNotaRequisicao UmItem(int quantidade = 2) =>
        new([new ItemDeNotaRequisicao(Guid.CreateVersion7(), quantidade)]);

    [Fact]
    public async Task Nota_criada_deve_nascer_aberta_com_numero_sequencial()
    {
        var cliente = _fabrica.CreateClient();

        var primeira = await (await cliente.PostAsJsonAsync("/notas", UmItem()))
            .Content.ReadFromJsonAsync<NotaResposta>();
        var segunda = await (await cliente.PostAsJsonAsync("/notas", UmItem()))
            .Content.ReadFromJsonAsync<NotaResposta>();

        primeira!.Status.Should().Be("Aberta");
        segunda!.Numero.Should().BeGreaterThan(primeira.Numero);
    }

    [Fact]
    public async Task Nota_sem_itens_deve_ser_recusada_com_400()
    {
        var cliente = _fabrica.CreateClient();

        var resposta = await cliente.PostAsJsonAsync("/notas",
            new CriarNotaRequisicao([]));

        resposta.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Deve_recuperar_a_nota_com_seus_itens()
    {
        var cliente = _fabrica.CreateClient();
        var criada = await (await cliente.PostAsJsonAsync("/notas", UmItem(3)))
            .Content.ReadFromJsonAsync<NotaResposta>();

        var recuperada = await cliente.GetFromJsonAsync<NotaResposta>($"/notas/{criada!.Id}");

        recuperada!.Itens.Should().ContainSingle().Which.Quantidade.Should().Be(3);
    }

    [Fact]
    public async Task Deve_substituir_os_itens_de_uma_nota_aberta()
    {
        var cliente = _fabrica.CreateClient();
        var criada = await (await cliente.PostAsJsonAsync("/notas", UmItem(2)))
            .Content.ReadFromJsonAsync<NotaResposta>();

        var novos = new CriarNotaRequisicao(
            [new ItemDeNotaRequisicao(Guid.CreateVersion7(), 7)]);
        var resposta = await cliente.PutAsJsonAsync($"/notas/{criada!.Id}", novos);

        resposta.StatusCode.Should().Be(HttpStatusCode.OK);
        var atualizada = await resposta.Content.ReadFromJsonAsync<NotaResposta>();
        atualizada!.Itens.Should().ContainSingle().Which.Quantidade.Should().Be(7);
    }

    [Fact]
    public async Task Deve_filtrar_a_listagem_por_status()
    {
        var cliente = _fabrica.CreateClient();
        await cliente.PostAsJsonAsync("/notas", UmItem());

        var pagina = await cliente.GetFromJsonAsync<PaginaDe<NotaResposta>>("/notas?status=Aberta");

        pagina!.Itens.Should().NotBeEmpty().And.OnlyContain(n => n.Status == "Aberta");
    }
}
