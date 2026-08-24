using Korp.Compartilhado.Excecoes;

namespace Korp.Faturamento.Domain;

/// <summary>
/// 503: o Estoque não respondeu, mesmo após as retentativas. É a única falha
/// deste fluxo em que faz sentido o usuário tentar de novo mais tarde.
/// </summary>
public sealed class EstoqueIndisponivelException(string detalhe, Exception? interna = null)
    : ExcecaoDeDominio("estoque_indisponivel",
        $"O serviço de estoque está indisponível no momento. {detalhe}")
{
    public override int StatusHttp => 503;
    public Exception? Interna { get; } = interna;
}

/// <summary>
/// 422: o Estoque respondeu, e a resposta foi "não dá". Retentar é inútil.
/// </summary>
public sealed class SaldoInsuficienteNoEstoqueException(string detalhe, int? disponivel, int? solicitado)
    : ExcecaoDeDominio("saldo_insuficiente", detalhe)
{
    public int? Disponivel { get; } = disponivel;
    public int? Solicitado { get; } = solicitado;
    public override int StatusHttp => 422;
}
