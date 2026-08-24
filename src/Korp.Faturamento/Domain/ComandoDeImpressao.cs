namespace Korp.Faturamento.Domain;

public enum StatusDoComando { Processando = 1, Concluido = 2, Falhou = 3 }

/// <summary>
/// Ledger de idempotência da impressão. A chave é a PK: uma segunda requisição
/// com a mesma chave encontra o registro e devolve a resposta original em vez
/// de reexecutar o efeito colateral.
/// </summary>
public sealed class ComandoDeImpressao
{
    public string IdempotencyKey { get; private set; } = null!;
    public Guid NotaFiscalId { get; private set; }
    public StatusDoComando Status { get; private set; }
    public string? RespostaJson { get; private set; }
    public DateTimeOffset CriadoEm { get; private set; }
    public DateTimeOffset? FinalizadoEm { get; private set; }

    private ComandoDeImpressao() { }

    public static ComandoDeImpressao Iniciar(string idempotencyKey, Guid notaFiscalId) => new()
    {
        IdempotencyKey = idempotencyKey,
        NotaFiscalId = notaFiscalId,
        Status = StatusDoComando.Processando,
        CriadoEm = DateTimeOffset.UtcNow
    };

    public void Concluir(string respostaJson)
    {
        Status = StatusDoComando.Concluido;
        RespostaJson = respostaJson;
        FinalizadoEm = DateTimeOffset.UtcNow;
    }

    public void Falhar(string respostaJson)
    {
        Status = StatusDoComando.Falhou;
        RespostaJson = respostaJson;
        FinalizadoEm = DateTimeOffset.UtcNow;
    }
}
