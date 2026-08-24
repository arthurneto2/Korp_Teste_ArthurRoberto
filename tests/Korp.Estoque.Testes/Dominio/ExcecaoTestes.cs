using FluentAssertions;
using Korp.Compartilhado.Excecoes;
using Xunit;

namespace Korp.Estoque.Testes.Dominio;

public class ExcecaoTestes
{
    [Fact]
    public void ValidacaoDeDominio_deve_mapear_para_400()
    {
        var excecao = new ValidacaoDeDominioException("campo obrigatório");

        excecao.StatusHttp.Should().Be(400);
        excecao.Codigo.Should().Be("validacao_dominio");
        excecao.Message.Should().Be("campo obrigatório");
    }

    [Fact]
    public void RecursoNaoEncontrado_deve_mapear_para_404_e_citar_a_chave()
    {
        var excecao = new RecursoNaoEncontradoException("Produto", "ABC-123");

        excecao.StatusHttp.Should().Be(404);
        excecao.Codigo.Should().Be("recurso_nao_encontrado");
        excecao.Message.Should().Contain("ABC-123");
    }

    [Fact]
    public void ConflitoDeEstado_deve_mapear_para_409_com_codigo_proprio()
    {
        var excecao = new ConflitoDeEstadoException("nota_nao_esta_aberta", "A nota já foi fechada.");

        excecao.StatusHttp.Should().Be(409);
        excecao.Codigo.Should().Be("nota_nao_esta_aberta");
    }
}
