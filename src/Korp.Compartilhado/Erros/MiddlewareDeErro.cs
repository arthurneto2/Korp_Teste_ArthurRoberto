using Korp.Compartilhado.Excecoes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Korp.Compartilhado.Erros;

public static class MiddlewareDeErro
{
    /// <summary>
    /// Ponto único de tradução de exceção para resposta HTTP. É o que permite
    /// que nenhum endpoint tenha try/catch: a entidade lança, isto responde.
    /// </summary>
    public static IApplicationBuilder UseMiddlewareDeErro(this IApplicationBuilder app) =>
        app.UseExceptionHandler(builder => builder.Run(async contexto =>
        {
            var excecao = contexto.Features.Get<IExceptionHandlerFeature>()?.Error;
            var logger = contexto.RequestServices
                .GetRequiredService<ILoggerFactory>().CreateLogger("Erro");

            var (status, codigo, titulo, detalhe) = excecao switch
            {
                ExcecaoDeDominio e => (e.StatusHttp, e.Codigo, TituloPara(e.StatusHttp), e.Message),
                _ => (500, "erro_interno", "Erro interno",
                      "Ocorreu um erro inesperado ao processar a requisição.")
            };

            if (status >= 500)
                logger.LogError(excecao, "Falha não tratada em {Caminho}", contexto.Request.Path);
            else
                logger.LogWarning("Regra de negócio recusou {Caminho}: {Codigo}",
                    contexto.Request.Path, codigo);

            var problema = new ProblemDetails
            {
                Status = status,
                Title = titulo,
                Detail = detalhe,
                Instance = contexto.Request.Path
            };
            problema.Extensions["codigo"] = codigo;
            problema.Extensions["correlationId"] = contexto.TraceIdentifier;

            // Detalhes estruturados que o frontend usa para montar a mensagem.
            // Propriedades do tipo Exception ficam de fora: alem de nao
            // interessarem ao cliente, quebram a serializacao do ProblemDetails
            // e fariam o proprio handler de erro falhar.
            if (excecao is ExcecaoDeDominio dominio)
                foreach (var propriedade in dominio.GetType().GetProperties()
                             .Where(p => p.DeclaringType == dominio.GetType()
                                         && !typeof(Exception).IsAssignableFrom(p.PropertyType)))
                    problema.Extensions[char.ToLowerInvariant(propriedade.Name[0]) + propriedade.Name[1..]]
                        = propriedade.GetValue(dominio);

            contexto.Response.StatusCode = status;
            // O contentType vai no proprio WriteAsJsonAsync: atribuir
            // Response.ContentType antes nao adianta, o serializador o
            // sobrescreve com application/json.
            await contexto.Response.WriteAsJsonAsync(
                problema, options: null, contentType: "application/problem+json");
        }));

    private static string TituloPara(int status) => status switch
    {
        400 => "Requisição inválida",
        404 => "Recurso não encontrado",
        409 => "Conflito de estado",
        422 => "Regra de negócio não atendida",
        503 => "Serviço indisponível",
        _   => "Erro"
    };
}
