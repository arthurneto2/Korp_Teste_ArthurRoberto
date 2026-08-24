using FluentAssertions;
using Korp.Compartilhado.Excecoes;
using Korp.Estoque.Domain;
using Xunit;

namespace Korp.Estoque.Testes.Dominio;

public class ProdutoTestes
{
    [Fact]
    public void Criar_deve_normalizar_codigo_e_aparar_descricao()
    {
        var produto = Produto.Criar(" abc-123 ", "  Parafuso M8  ", 10);

        produto.Codigo.Should().Be("ABC-123");
        produto.Descricao.Should().Be("Parafuso M8");
        produto.Saldo.Should().Be(10);
        produto.Id.Should().NotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("", "Parafuso")]
    [InlineData("   ", "Parafuso")]
    [InlineData("ABC", "")]
    public void Criar_deve_recusar_codigo_ou_descricao_vazios(string codigo, string descricao)
    {
        var acao = () => Produto.Criar(codigo, descricao, 1);

        acao.Should().Throw<ValidacaoDeDominioException>();
    }

    [Fact]
    public void Criar_deve_recusar_saldo_inicial_negativo()
    {
        var acao = () => Produto.Criar("ABC", "Parafuso", -1);

        acao.Should().Throw<ValidacaoDeDominioException>();
    }

    [Fact]
    public void Debitar_deve_reduzir_o_saldo()
    {
        var produto = Produto.Criar("ABC", "Parafuso", 10);

        produto.Debitar(2);

        produto.Saldo.Should().Be(8);
    }

    [Fact]
    public void Debitar_deve_permitir_zerar_o_saldo()
    {
        var produto = Produto.Criar("ABC", "Parafuso", 3);

        produto.Debitar(3);

        produto.Saldo.Should().Be(0);
    }

    [Fact]
    public void Debitar_acima_do_saldo_deve_lancar_com_os_numeros_do_conflito()
    {
        var produto = Produto.Criar("ABC", "Parafuso", 1);

        var acao = () => produto.Debitar(2);

        acao.Should().Throw<SaldoInsuficienteException>()
            .Which.Should().Match<SaldoInsuficienteException>(e =>
                e.Disponivel == 1 && e.Solicitado == 2 && e.CodigoProduto == "ABC");
        produto.Saldo.Should().Be(1, "um débito recusado não pode alterar o saldo");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Debitar_deve_recusar_quantidade_nao_positiva(int quantidade)
    {
        var produto = Produto.Criar("ABC", "Parafuso", 10);

        var acao = () => produto.Debitar(quantidade);

        acao.Should().Throw<ValidacaoDeDominioException>();
    }

    [Fact]
    public void Creditar_deve_devolver_o_saldo_na_compensacao()
    {
        var produto = Produto.Criar("ABC", "Parafuso", 10);
        produto.Debitar(4);

        produto.Creditar(4);

        produto.Saldo.Should().Be(10);
    }
}
