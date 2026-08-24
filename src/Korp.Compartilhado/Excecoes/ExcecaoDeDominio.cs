namespace Korp.Compartilhado.Excecoes;

/// <summary>
/// Base de toda exceção que representa uma decisão do domínio, não uma falha
/// técnica. O middleware de erro usa StatusHttp e Codigo para montar o
/// ProblemDetails, o que elimina try/catch nos endpoints.
/// </summary>
public abstract class ExcecaoDeDominio(string codigo, string mensagem) : Exception(mensagem)
{
    public string Codigo { get; } = codigo;
    public abstract int StatusHttp { get; }
}

public sealed class ValidacaoDeDominioException(string mensagem)
    : ExcecaoDeDominio("validacao_dominio", mensagem)
{
    public override int StatusHttp => 400;
}

public sealed class RecursoNaoEncontradoException(string recurso, object chave)
    : ExcecaoDeDominio("recurso_nao_encontrado", $"{recurso} '{chave}' não foi encontrado.")
{
    public override int StatusHttp => 404;
}

public sealed class ConflitoDeEstadoException(string codigo, string mensagem)
    : ExcecaoDeDominio(codigo, mensagem)
{
    public override int StatusHttp => 409;
}

/// <summary>
/// Erro de entrada que precisa de um código próprio para o frontend distinguir
/// — por exemplo, header de idempotência ausente.
/// </summary>
public sealed class ValidacaoDeDominioExceptionComCodigo(string codigo, string mensagem)
    : ExcecaoDeDominio(codigo, mensagem)
{
    public override int StatusHttp => 400;
}
