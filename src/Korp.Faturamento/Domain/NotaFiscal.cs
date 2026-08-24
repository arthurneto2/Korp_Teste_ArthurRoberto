using Korp.Compartilhado.Excecoes;

namespace Korp.Faturamento.Domain;

public enum StatusDaNota { Aberta = 1, Processando = 2, Fechada = 3 }

public sealed class NotaFiscal
{
    private readonly List<ItemDeNota> _itens = [];

    public Guid Id { get; private set; }
    public int Numero { get; private set; }
    public StatusDaNota Status { get; private set; }
    public DateTimeOffset CriadoEm { get; private set; }
    public DateTimeOffset? ImpressaEm { get; private set; }

    public IReadOnlyList<ItemDeNota> Itens => _itens;

    private NotaFiscal() { }

    public static NotaFiscal Criar() => new()
    {
        Id = Guid.CreateVersion7(),
        Status = StatusDaNota.Aberta,
        CriadoEm = DateTimeOffset.UtcNow
    };

    /// <summary>
    /// O número real vem da SEQUENCE do PostgreSQL, atribuído na persistência.
    /// </summary>
    public void DefinirNumero(int numero)
    {
        if (Numero != 0)
            throw new ConflitoDeEstadoException(
                "numero_ja_definido", "A numeração da nota já foi atribuída.");
        Numero = numero;
    }

    public void AdicionarItem(Guid produtoId, string codigo, string descricao, int quantidade)
    {
        ExigirAberta();

        var existente = _itens.SingleOrDefault(i => i.ProdutoId == produtoId);
        if (existente is not null)
        {
            existente.SomarQuantidade(quantidade);
            return;
        }

        _itens.Add(ItemDeNota.Criar(Id, produtoId, codigo, descricao, quantidade));
    }

    public void RemoverItem(Guid produtoId)
    {
        ExigirAberta();

        var item = _itens.SingleOrDefault(i => i.ProdutoId == produtoId)
            ?? throw new RecursoNaoEncontradoException("Item da nota", produtoId);

        _itens.Remove(item);
    }

    public void LimparItens()
    {
        ExigirAberta();
        _itens.Clear();
    }

    /// <summary>Aberta → Processando. Ponto de entrada da impressão.</summary>
    public void IniciarImpressao()
    {
        ExigirAberta();

        if (_itens.Count == 0)
            throw new ConflitoDeEstadoException(
                "nota_sem_itens", "Não é possível imprimir uma nota sem itens.");

        Status = StatusDaNota.Processando;
    }

    /// <summary>Processando → Fechada. Só após o Estoque confirmar o débito.</summary>
    public void ConcluirImpressao()
    {
        if (Status != StatusDaNota.Processando)
            throw new ConflitoDeEstadoException(
                "nota_nao_esta_processando",
                "Só é possível concluir a impressão de uma nota em processamento.");

        Status = StatusDaNota.Fechada;
        ImpressaEm = DateTimeOffset.UtcNow;
    }

    /// <summary>Processando → Aberta. Usado quando a impressão falha.</summary>
    public void ReverterImpressao()
    {
        if (Status != StatusDaNota.Processando)
            throw new ConflitoDeEstadoException(
                "nota_nao_esta_processando",
                "Só é possível reverter uma nota em processamento.");

        Status = StatusDaNota.Aberta;
        ImpressaEm = null;
    }

    private void ExigirAberta()
    {
        if (Status != StatusDaNota.Aberta)
            throw new ConflitoDeEstadoException(
                "nota_nao_esta_aberta",
                $"A operação exige uma nota Aberta, mas a nota {Numero} está {Status}.");
    }
}
