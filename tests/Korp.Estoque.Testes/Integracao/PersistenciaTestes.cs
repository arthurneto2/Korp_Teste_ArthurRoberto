using FluentAssertions;
using Korp.Estoque.Domain;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Korp.Estoque.Testes.Integracao;

public class PersistenciaTestes(BancoDeTesteFixture fixture) : IClassFixture<BancoDeTesteFixture>
{
    [Fact]
    public async Task Deve_gravar_e_recuperar_um_produto()
    {
        await using var contexto = fixture.CriarContexto();
        var produto = Produto.Criar($"COD-{Guid.NewGuid():N}"[..12], "Parafuso M8", 10);

        contexto.Produtos.Add(produto);
        await contexto.SaveChangesAsync();

        await using var outroContexto = fixture.CriarContexto();
        var recuperado = await outroContexto.Produtos.SingleAsync(p => p.Id == produto.Id);
        recuperado.Descricao.Should().Be("Parafuso M8");
        recuperado.Saldo.Should().Be(10);
    }

    [Fact]
    public async Task Codigo_duplicado_deve_ser_recusado_pelo_banco()
    {
        var codigo = $"DUP-{Guid.NewGuid():N}"[..12];
        await using var contexto = fixture.CriarContexto();
        contexto.Produtos.Add(Produto.Criar(codigo, "Primeiro", 1));
        await contexto.SaveChangesAsync();

        await using var segundo = fixture.CriarContexto();
        segundo.Produtos.Add(Produto.Criar(codigo, "Segundo", 1));

        var acao = async () => await segundo.SaveChangesAsync();

        await acao.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Saldo_negativo_deve_ser_recusado_pelo_CHECK_do_banco()
    {
        await using var contexto = fixture.CriarContexto();
        var produto = Produto.Criar($"NEG-{Guid.NewGuid():N}"[..12], "Parafuso", 1);
        contexto.Produtos.Add(produto);
        await contexto.SaveChangesAsync();

        // Burla deliberadamente o domínio para provar que o banco também protege.
        await using var outro = fixture.CriarContexto();
        var acao = async () => await outro.Database.ExecuteSqlAsync(
            $"UPDATE produtos SET saldo = -1 WHERE id = {produto.Id}");

        await acao.Should().ThrowAsync<Npgsql.PostgresException>();
    }

    [Fact]
    public async Task Idempotency_key_duplicada_deve_ser_recusada_pelo_indice_unico()
    {
        var chave = Guid.NewGuid().ToString();
        var notaId = Guid.CreateVersion7();
        var produtoId = Guid.CreateVersion7();

        await using var contexto = fixture.CriarContexto();
        contexto.Movimentacoes.Add(MovimentacaoEstoque.Debito(produtoId, 1, chave, notaId));
        await contexto.SaveChangesAsync();

        await using var segundo = fixture.CriarContexto();
        segundo.Movimentacoes.Add(MovimentacaoEstoque.Debito(produtoId, 1, chave, notaId));

        var acao = async () => await segundo.SaveChangesAsync();

        await acao.Should().ThrowAsync<DbUpdateException>();
    }
}
