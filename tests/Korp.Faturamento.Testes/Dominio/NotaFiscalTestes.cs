using FluentAssertions;
using Korp.Compartilhado.Excecoes;
using Korp.Faturamento.Domain;
using Xunit;

namespace Korp.Faturamento.Testes.Dominio;

public class NotaFiscalTestes
{
    private static NotaFiscal NotaComUmItem()
    {
        var nota = NotaFiscal.Criar();
        nota.AdicionarItem(Guid.CreateVersion7(), "PAR-M8", "Parafuso M8", 2);
        return nota;
    }

    [Fact]
    public void Nota_nova_deve_nascer_aberta_e_sem_itens()
    {
        var nota = NotaFiscal.Criar();

        nota.Status.Should().Be(StatusDaNota.Aberta);
        nota.Itens.Should().BeEmpty();
        nota.ImpressaEm.Should().BeNull();
    }

    [Fact]
    public void AdicionarItem_deve_guardar_snapshot_do_produto()
    {
        var produtoId = Guid.CreateVersion7();
        var nota = NotaFiscal.Criar();

        nota.AdicionarItem(produtoId, "PAR-M8", "Parafuso M8", 3);

        var item = nota.Itens.Single();
        item.ProdutoCodigo.Should().Be("PAR-M8");
        item.ProdutoDescricao.Should().Be("Parafuso M8");
        item.Quantidade.Should().Be(3);
    }

    [Fact]
    public void AdicionarItem_repetido_deve_somar_a_quantidade()
    {
        var produtoId = Guid.CreateVersion7();
        var nota = NotaFiscal.Criar();

        nota.AdicionarItem(produtoId, "PAR-M8", "Parafuso M8", 2);
        nota.AdicionarItem(produtoId, "PAR-M8", "Parafuso M8", 3);

        nota.Itens.Should().ContainSingle().Which.Quantidade.Should().Be(5);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AdicionarItem_deve_recusar_quantidade_nao_positiva(int quantidade)
    {
        var nota = NotaFiscal.Criar();

        var acao = () => nota.AdicionarItem(Guid.CreateVersion7(), "A", "B", quantidade);

        acao.Should().Throw<ValidacaoDeDominioException>();
    }

    [Fact]
    public void IniciarImpressao_deve_mover_de_aberta_para_processando()
    {
        var nota = NotaComUmItem();

        nota.IniciarImpressao();

        nota.Status.Should().Be(StatusDaNota.Processando);
    }

    [Fact]
    public void IniciarImpressao_sem_itens_deve_ser_recusada()
    {
        var nota = NotaFiscal.Criar();

        var acao = () => nota.IniciarImpressao();

        acao.Should().Throw<ConflitoDeEstadoException>()
            .Which.Codigo.Should().Be("nota_sem_itens");
    }

    [Fact]
    public void IniciarImpressao_de_nota_fechada_deve_ser_recusada()
    {
        var nota = NotaComUmItem();
        nota.IniciarImpressao();
        nota.ConcluirImpressao();

        var acao = () => nota.IniciarImpressao();

        acao.Should().Throw<ConflitoDeEstadoException>()
            .Which.Codigo.Should().Be("nota_nao_esta_aberta");
    }

    [Fact]
    public void ConcluirImpressao_deve_fechar_e_carimbar_a_data()
    {
        var nota = NotaComUmItem();
        nota.IniciarImpressao();

        nota.ConcluirImpressao();

        nota.Status.Should().Be(StatusDaNota.Fechada);
        nota.ImpressaEm.Should().NotBeNull();
    }

    [Fact]
    public void ReverterImpressao_deve_devolver_a_nota_para_aberta()
    {
        var nota = NotaComUmItem();
        nota.IniciarImpressao();

        nota.ReverterImpressao();

        nota.Status.Should().Be(StatusDaNota.Aberta);
        nota.ImpressaEm.Should().BeNull();
    }

    [Fact]
    public void Nota_fechada_nao_pode_receber_novos_itens()
    {
        var nota = NotaComUmItem();
        nota.IniciarImpressao();
        nota.ConcluirImpressao();

        var acao = () => nota.AdicionarItem(Guid.CreateVersion7(), "X", "Y", 1);

        acao.Should().Throw<ConflitoDeEstadoException>();
    }
}
