using Korp.Estoque.Domain;

namespace Korp.Estoque.Application;

public record CriarProdutoRequisicao(string Codigo, string Descricao, int Saldo);
public record AtualizarProdutoRequisicao(string Descricao);
public record ProdutoResposta(Guid Id, string Codigo, string Descricao, int Saldo);

public record PaginaDe<T>(IReadOnlyList<T> Itens, int Total, int Pagina, int Tamanho);

public record ItemDeReservaRequisicao(Guid ProdutoId, int Quantidade);
public record ReservaRequisicao(Guid NotaFiscalId, IReadOnlyList<ItemDeReservaRequisicao> Itens);
public record ItemDeReservaResposta(Guid ProdutoId, string Codigo, int Quantidade, int SaldoResultante);
public record ReservaResposta(
    string IdempotencyKey,
    Guid NotaFiscalId,
    IReadOnlyList<ItemDeReservaResposta> Itens,
    bool Reaproveitada);

public static class ProjecoesDeProduto
{
    /// LINQ: expressão traduzida para SQL, projetando apenas as colunas
    /// necessárias — o EF não materializa a entidade inteira.
    public static IQueryable<ProdutoResposta> ProjetarParaResposta(this IQueryable<Produto> consulta) =>
        consulta.Select(p => new ProdutoResposta(p.Id, p.Codigo, p.Descricao, p.Saldo));
}
