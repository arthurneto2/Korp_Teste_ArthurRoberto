using Korp.Faturamento.Domain;

namespace Korp.Faturamento.Application;

public record ItemDeNotaRequisicao(Guid ProdutoId, int Quantidade);
public record CriarNotaRequisicao(IReadOnlyList<ItemDeNotaRequisicao> Itens);

public record ItemDeNotaResposta(
    Guid ProdutoId, string ProdutoCodigo, string ProdutoDescricao, int Quantidade);

public record NotaResposta(
    Guid Id,
    int Numero,
    string Status,
    DateTimeOffset CriadoEm,
    DateTimeOffset? ImpressaEm,
    IReadOnlyList<ItemDeNotaResposta> Itens);

public record PaginaDe<T>(IReadOnlyList<T> Itens, int Total, int Pagina, int Tamanho);

public record ImpressaoResposta(
    Guid NotaFiscalId, int Numero, string Status, DateTimeOffset ImpressaEm, bool Reaproveitada);

// Contrato do serviço de Estoque, visto pelo Faturamento.
public record ProdutoDoEstoque(Guid Id, string Codigo, string Descricao, int Saldo);
public record ItemDeReservaRequisicao(Guid ProdutoId, int Quantidade);
public record ReservaRequisicao(Guid NotaFiscalId, IReadOnlyList<ItemDeReservaRequisicao> Itens);
public record ItemDeReservaResposta(Guid ProdutoId, string Codigo, int Quantidade, int SaldoResultante);
public record ReservaResposta(
    string IdempotencyKey, Guid NotaFiscalId,
    IReadOnlyList<ItemDeReservaResposta> Itens, bool Reaproveitada);

public static class ProjecoesDeNota
{
    public static NotaResposta ParaResposta(this NotaFiscal nota) => new(
        nota.Id,
        nota.Numero,
        nota.Status.ToString(),
        nota.CriadoEm,
        nota.ImpressaEm,
        nota.Itens.Select(i => new ItemDeNotaResposta(
            i.ProdutoId, i.ProdutoCodigo, i.ProdutoDescricao, i.Quantidade)).ToList());
}
