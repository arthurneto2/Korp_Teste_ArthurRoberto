using Korp.Compartilhado.Excecoes;

namespace Korp.Faturamento.Domain;

/// <summary>
/// Código e descrição são snapshot: um documento fiscal não pode mudar de
/// conteúdo porque alguém renomeou o produto depois. Também evita chamada
/// cruzada ao Estoque só para exibir a nota.
/// </summary>
public sealed class ItemDeNota
{
    public Guid Id { get; private set; }
    public Guid NotaFiscalId { get; private set; }
    public Guid ProdutoId { get; private set; }
    public string ProdutoCodigo { get; private set; } = null!;
    public string ProdutoDescricao { get; private set; } = null!;
    public int Quantidade { get; private set; }

    private ItemDeNota() { }

    internal static ItemDeNota Criar(
        Guid notaFiscalId, Guid produtoId, string codigo, string descricao, int quantidade)
    {
        if (produtoId == Guid.Empty)
            throw new ValidacaoDeDominioException("O produto do item é obrigatório.");
        if (string.IsNullOrWhiteSpace(codigo))
            throw new ValidacaoDeDominioException("O código do produto é obrigatório.");
        if (quantidade <= 0)
            throw new ValidacaoDeDominioException("A quantidade do item deve ser maior que zero.");

        return new ItemDeNota
        {
            Id = Guid.CreateVersion7(),
            NotaFiscalId = notaFiscalId,
            ProdutoId = produtoId,
            ProdutoCodigo = codigo.Trim().ToUpperInvariant(),
            ProdutoDescricao = descricao.Trim(),
            Quantidade = quantidade
        };
    }

    internal void SomarQuantidade(int quantidade)
    {
        if (quantidade <= 0)
            throw new ValidacaoDeDominioException("A quantidade do item deve ser maior que zero.");
        Quantidade += quantidade;
    }
}
