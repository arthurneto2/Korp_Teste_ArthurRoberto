namespace Korp.Estoque.Domain;

public enum TipoDeMovimentacao { Debito = 1, Credito = 2 }

/// <summary>
/// Registro imutável de uma alteração de saldo. A IdempotencyKey tem índice
/// UNIQUE: é o banco, e não a aplicação, que impede o débito duplicado.
/// </summary>
public sealed class MovimentacaoEstoque
{
    public Guid Id { get; private set; }
    public Guid ProdutoId { get; private set; }
    public int Quantidade { get; private set; }
    public TipoDeMovimentacao Tipo { get; private set; }
    public string IdempotencyKey { get; private set; } = null!;
    public Guid NotaFiscalId { get; private set; }
    public DateTimeOffset CriadoEm { get; private set; }

    private MovimentacaoEstoque() { }

    private static MovimentacaoEstoque Criar(
        Guid produtoId, int quantidade, TipoDeMovimentacao tipo,
        string idempotencyKey, Guid notaFiscalId) => new()
    {
        Id = Guid.CreateVersion7(),
        ProdutoId = produtoId,
        Quantidade = quantidade,
        Tipo = tipo,
        IdempotencyKey = idempotencyKey,
        NotaFiscalId = notaFiscalId,
        CriadoEm = DateTimeOffset.UtcNow
    };

    public static MovimentacaoEstoque Debito(
        Guid produtoId, int quantidade, string idempotencyKey, Guid notaFiscalId)
        => Criar(produtoId, quantidade, TipoDeMovimentacao.Debito, idempotencyKey, notaFiscalId);

    public static MovimentacaoEstoque Credito(
        Guid produtoId, int quantidade, string idempotencyKey, Guid notaFiscalId)
        => Criar(produtoId, quantidade, TipoDeMovimentacao.Credito, idempotencyKey, notaFiscalId);
}
