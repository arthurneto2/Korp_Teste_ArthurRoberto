using Korp.Compartilhado.Excecoes;

namespace Korp.Estoque.Domain;

/// <summary>
/// 422: a requisição está bem formada, mas o estado do estoque não permite
/// atendê-la. Não é retentável — retentar não muda o resultado.
/// </summary>
public sealed class SaldoInsuficienteException(
    Guid produtoId, string codigoProduto, int disponivel, int solicitado)
    : ExcecaoDeDominio(
        "saldo_insuficiente",
        $"Saldo insuficiente para o produto {codigoProduto}: disponível {disponivel}, solicitado {solicitado}.")
{
    public Guid ProdutoId { get; } = produtoId;
    public string CodigoProduto { get; } = codigoProduto;
    public int Disponivel { get; } = disponivel;
    public int Solicitado { get; } = solicitado;

    public override int StatusHttp => 422;
}
