using FluentValidation;
using Korp.Compartilhado.Excecoes;
using Korp.Estoque.Application;

namespace Korp.Estoque.Api;

public static class EndpointsDeReserva
{
    public const string HeaderIdempotencia = "Idempotency-Key";

    public static IEndpointRouteBuilder MapEndpointsDeReserva(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/reservas").WithTags("Reservas");

        grupo.MapPost("/", async (
            ReservaRequisicao requisicao,
            HttpContext contextoHttp,
            IValidator<ReservaRequisicao> validador,
            ServicoDeReserva servico,
            CancellationToken ct) =>
        {
            var chave = LerChaveObrigatoria(contextoHttp);

            var resultado = await validador.ValidateAsync(requisicao, ct);
            if (!resultado.IsValid)
                throw new ValidacaoDeDominioException(
                    string.Join(" ", resultado.Errors.Select(e => e.ErrorMessage)));

            return Results.Ok(await servico.Reservar(chave, requisicao, ct));
        });

        grupo.MapDelete("/{idempotencyKey}", async (
            string idempotencyKey,
            ServicoDeReserva servico,
            CancellationToken ct) =>
        {
            await servico.Cancelar(idempotencyKey, ct);
            return Results.NoContent();
        });

        return app;
    }

    internal static string LerChaveObrigatoria(HttpContext contexto)
    {
        if (!contexto.Request.Headers.TryGetValue(HeaderIdempotencia, out var valor)
            || string.IsNullOrWhiteSpace(valor))
        {
            throw new ValidacaoDeDominioExceptionComCodigo(
                "idempotency_key_ausente",
                $"O header {HeaderIdempotencia} é obrigatório nesta operação.");
        }

        return valor.ToString();
    }
}
