using Korp.Compartilhado.Excecoes;

namespace Korp.Estoque.Domain;

public sealed class Produto
{
    public Guid Id { get; private set; }
    public string Codigo { get; private set; } = null!;
    public string Descricao { get; private set; } = null!;
    public int Saldo { get; private set; }

    // Exigido pelo EF Core para materializar a entidade.
    private Produto() { }

    public static Produto Criar(string codigo, string descricao, int saldoInicial)
    {
        if (string.IsNullOrWhiteSpace(codigo))
            throw new ValidacaoDeDominioException("O código do produto é obrigatório.");
        if (string.IsNullOrWhiteSpace(descricao))
            throw new ValidacaoDeDominioException("A descrição do produto é obrigatória.");
        if (saldoInicial < 0)
            throw new ValidacaoDeDominioException("O saldo inicial não pode ser negativo.");

        return new Produto
        {
            // UUID v7 é ordenado por tempo: melhora a localidade do índice
            // em relação ao v4 aleatório.
            Id = Guid.CreateVersion7(),
            Codigo = codigo.Trim().ToUpperInvariant(),
            Descricao = descricao.Trim(),
            Saldo = saldoInicial
        };
    }

    public void AlterarDados(string descricao)
    {
        if (string.IsNullOrWhiteSpace(descricao))
            throw new ValidacaoDeDominioException("A descrição do produto é obrigatória.");

        Descricao = descricao.Trim();
    }

    /// <summary>Baixa de saldo pela impressão de uma nota fiscal.</summary>
    public void Debitar(int quantidade)
    {
        if (quantidade <= 0)
            throw new ValidacaoDeDominioException("A quantidade a debitar deve ser maior que zero.");
        if (quantidade > Saldo)
            throw new SaldoInsuficienteException(Id, Codigo, Saldo, quantidade);

        Saldo -= quantidade;
    }

    /// <summary>Estorno de saldo na compensação de uma reserva.</summary>
    public void Creditar(int quantidade)
    {
        if (quantidade <= 0)
            throw new ValidacaoDeDominioException("A quantidade a creditar deve ser maior que zero.");

        Saldo += quantidade;
    }
}
