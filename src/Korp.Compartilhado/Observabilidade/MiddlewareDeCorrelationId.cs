using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

namespace Korp.Compartilhado.Observabilidade;

public static class MiddlewareDeCorrelationId
{
    public const string Header = "X-Correlation-Id";

    /// <summary>
    /// Propaga um identificador único por requisição. É o que permite seguir,
    /// nos logs, uma impressão atravessando Faturamento e Estoque.
    /// </summary>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) =>
        app.Use(async (contexto, proximo) =>
        {
            var correlationId = contexto.Request.Headers.TryGetValue(Header, out var valor)
                                && !string.IsNullOrWhiteSpace(valor)
                ? valor.ToString()
                : Guid.NewGuid().ToString();

            contexto.TraceIdentifier = correlationId;
            contexto.Response.Headers[Header] = correlationId;

            var logger = contexto.RequestServices
                .GetRequiredService<ILoggerFactory>().CreateLogger("Requisicao");

            using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
                await proximo();
        });
}
