using FluentValidation;
using Korp.Compartilhado.Excecoes;
using Korp.Faturamento.Application;
using Korp.Faturamento.Domain;
using Korp.Faturamento.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Korp.Faturamento.Api;

public static class EndpointsDeNota
{
    public static IEndpointRouteBuilder MapEndpointsDeNota(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/notas").WithTags("Notas Fiscais");

        grupo.MapGet("/", async (
            FaturamentoDbContext contexto,
            string? status,
            int pagina = 1,
            int tamanho = 20,
            CancellationToken ct = default) =>
        {
            var consulta = contexto.Notas.AsNoTracking().Include(n => n.Itens).AsQueryable();

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<StatusDaNota>(status, ignoreCase: true, out var statusFiltrado))
                    throw new ValidacaoDeDominioException($"Status inválido: {status}.");
                consulta = consulta.Where(n => n.Status == statusFiltrado);
            }

            var total = await consulta.CountAsync(ct);
            var notas = await consulta
                .OrderByDescending(n => n.Numero)
                .Skip((pagina - 1) * tamanho)
                .Take(tamanho)
                .ToListAsync(ct);

            return Results.Ok(new PaginaDe<NotaResposta>(
                notas.Select(n => n.ParaResposta()).ToList(), total, pagina, tamanho));
        });

        grupo.MapGet("/{id:guid}", async (Guid id, FaturamentoDbContext contexto, CancellationToken ct) =>
        {
            var nota = await BuscarNota(contexto, id, ct);
            return Results.Ok(nota.ParaResposta());
        });

        grupo.MapPost("/", async (
            CriarNotaRequisicao requisicao,
            IValidator<CriarNotaRequisicao> validador,
            ClienteDeEstoque estoque,
            FaturamentoDbContext contexto,
            CancellationToken ct) =>
        {
            await Validar(validador, requisicao, ct);

            var nota = NotaFiscal.Criar();
            nota.DefinirNumero(await contexto.ProximoNumeroDeNota(ct));
            await PreencherItens(nota, requisicao, estoque, ct);

            contexto.Notas.Add(nota);
            await contexto.SaveChangesAsync(ct);

            return Results.Created($"/notas/{nota.Id}", nota.ParaResposta());
        });

        grupo.MapPut("/{id:guid}", async (
            Guid id,
            CriarNotaRequisicao requisicao,
            IValidator<CriarNotaRequisicao> validador,
            ClienteDeEstoque estoque,
            FaturamentoDbContext contexto,
            CancellationToken ct) =>
        {
            await Validar(validador, requisicao, ct);

            var nota = await BuscarNota(contexto, id, ct);
            nota.LimparItens();                       // lança se a nota não estiver Aberta
            await PreencherItens(nota, requisicao, estoque, ct);
            await contexto.SaveChangesAsync(ct);

            return Results.Ok(nota.ParaResposta());
        });

        grupo.MapDelete("/{id:guid}", async (Guid id, FaturamentoDbContext contexto, CancellationToken ct) =>
        {
            var nota = await BuscarNota(contexto, id, ct);

            if (nota.Status != StatusDaNota.Aberta)
                throw new ConflitoDeEstadoException(
                    "nota_nao_esta_aberta", "Somente notas abertas podem ser excluídas.");

            contexto.Notas.Remove(nota);
            await contexto.SaveChangesAsync(ct);

            return Results.NoContent();
        });

        grupo.MapPost("/{id:guid}/imprimir", async (
            Guid id,
            HttpContext contextoHttp,
            ServicoDeImpressao servico,
            CancellationToken ct) =>
        {
            if (!contextoHttp.Request.Headers.TryGetValue("Idempotency-Key", out var chave)
                || string.IsNullOrWhiteSpace(chave))
            {
                throw new ValidacaoDeDominioExceptionComCodigo(
                    "idempotency_key_ausente",
                    "O header Idempotency-Key é obrigatório para imprimir uma nota.");
            }

            return Results.Ok(await servico.Imprimir(id, chave.ToString(), ct));
        });

        grupo.MapGet("/{id:guid}/pdf", async (
            Guid id,
            HttpContext contextoHttp,
            FaturamentoDbContext contexto,
            GeradorDePdf gerador,
            CancellationToken ct) =>
        {
            var nota = await BuscarNota(contexto, id, ct);

            if (nota.Status != StatusDaNota.Fechada)
                throw new ConflitoDeEstadoException(
                    "nota_nao_esta_fechada",
                    "O documento só fica disponível após a impressão da nota.");

            // inline, e não attachment: o ícone da lista promete abrir o
            // documento, e passar o nome de download ao Results.File faria o
            // navegador baixá-lo em vez de exibi-lo.
            contextoHttp.Response.Headers.ContentDisposition =
                $"inline; filename=\"nota-{nota.Numero:D6}.pdf\"";

            return Results.File(gerador.Gerar(nota), "application/pdf");
        });

        return app;
    }

    internal static async Task<NotaFiscal> BuscarNota(
        FaturamentoDbContext contexto, Guid id, CancellationToken ct) =>
        await contexto.Notas.Include(n => n.Itens).SingleOrDefaultAsync(n => n.Id == id, ct)
        ?? throw new RecursoNaoEncontradoException("Nota fiscal", id);

    private static async Task Validar(
        IValidator<CriarNotaRequisicao> validador, CriarNotaRequisicao requisicao, CancellationToken ct)
    {
        var resultado = await validador.ValidateAsync(requisicao, ct);
        if (!resultado.IsValid)
            throw new ValidacaoDeDominioException(
                string.Join(" ", resultado.Errors.Select(e => e.ErrorMessage)));
    }

    /// <summary>Busca os dados do produto no Estoque e grava o snapshot no item.</summary>
    private static async Task PreencherItens(
        NotaFiscal nota, CriarNotaRequisicao requisicao, ClienteDeEstoque estoque, CancellationToken ct)
    {
        foreach (var item in requisicao.Itens)
        {
            var produto = await estoque.ObterProduto(item.ProdutoId, ct);
            nota.AdicionarItem(produto.Id, produto.Codigo, produto.Descricao, item.Quantidade);
        }
    }
}
