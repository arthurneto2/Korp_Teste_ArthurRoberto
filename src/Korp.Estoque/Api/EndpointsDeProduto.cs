using FluentValidation;
using Korp.Compartilhado.Excecoes;
using Korp.Estoque.Application;
using Korp.Estoque.Domain;
using Korp.Estoque.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Korp.Estoque.Api;

public static class EndpointsDeProduto
{
    public static IEndpointRouteBuilder MapEndpointsDeProduto(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/produtos").WithTags("Produtos");

        grupo.MapGet("/", async (
            EstoqueDbContext contexto,
            string? busca,
            int pagina = 1,
            int tamanho = 20,
            CancellationToken ct = default) =>
        {
            // LINQ: filtro condicional composto antes de qualquer ida ao banco.
            var consulta = contexto.Produtos.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(busca))
            {
                var termo = $"%{busca.Trim()}%";
                consulta = consulta.Where(p =>
                    EF.Functions.ILike(p.Descricao, termo) || EF.Functions.ILike(p.Codigo, termo));
            }

            var total = await consulta.CountAsync(ct);
            var itens = await consulta
                .OrderBy(p => p.Codigo)
                .Skip((pagina - 1) * tamanho)
                .Take(tamanho)
                .ProjetarParaResposta()
                .ToListAsync(ct);

            return Results.Ok(new PaginaDe<ProdutoResposta>(itens, total, pagina, tamanho));
        });

        grupo.MapGet("/{id:guid}", async (Guid id, EstoqueDbContext contexto, CancellationToken ct) =>
        {
            var produto = await contexto.Produtos.AsNoTracking()
                .Where(p => p.Id == id)
                .ProjetarParaResposta()
                .SingleOrDefaultAsync(ct)
                ?? throw new RecursoNaoEncontradoException("Produto", id);

            return Results.Ok(produto);
        });

        grupo.MapPost("/", async (
            CriarProdutoRequisicao requisicao,
            IValidator<CriarProdutoRequisicao> validador,
            EstoqueDbContext contexto,
            CancellationToken ct) =>
        {
            var resultado = await validador.ValidateAsync(requisicao, ct);
            if (!resultado.IsValid)
                throw new ValidacaoDeDominioException(
                    string.Join(" ", resultado.Errors.Select(e => e.ErrorMessage)));

            var codigo = requisicao.Codigo.Trim().ToUpperInvariant();
            if (await contexto.Produtos.AnyAsync(p => p.Codigo == codigo, ct))
                throw new ConflitoDeEstadoException(
                    "codigo_duplicado", $"Já existe um produto com o código {codigo}.");

            var produto = Produto.Criar(requisicao.Codigo, requisicao.Descricao, requisicao.Saldo);
            contexto.Produtos.Add(produto);
            await contexto.SaveChangesAsync(ct);

            var resposta = new ProdutoResposta(produto.Id, produto.Codigo, produto.Descricao, produto.Saldo);
            return Results.Created($"/produtos/{produto.Id}", resposta);
        });

        grupo.MapPut("/{id:guid}", async (
            Guid id,
            AtualizarProdutoRequisicao requisicao,
            IValidator<AtualizarProdutoRequisicao> validador,
            EstoqueDbContext contexto,
            CancellationToken ct) =>
        {
            var resultado = await validador.ValidateAsync(requisicao, ct);
            if (!resultado.IsValid)
                throw new ValidacaoDeDominioException(
                    string.Join(" ", resultado.Errors.Select(e => e.ErrorMessage)));

            var produto = await contexto.Produtos.SingleOrDefaultAsync(p => p.Id == id, ct)
                ?? throw new RecursoNaoEncontradoException("Produto", id);

            produto.AlterarDados(requisicao.Descricao);
            await contexto.SaveChangesAsync(ct);

            return Results.Ok(new ProdutoResposta(produto.Id, produto.Codigo, produto.Descricao, produto.Saldo));
        });

        grupo.MapDelete("/{id:guid}", async (Guid id, EstoqueDbContext contexto, CancellationToken ct) =>
        {
            var produto = await contexto.Produtos.SingleOrDefaultAsync(p => p.Id == id, ct)
                ?? throw new RecursoNaoEncontradoException("Produto", id);

            if (await contexto.Movimentacoes.AnyAsync(m => m.ProdutoId == id, ct))
                throw new ConflitoDeEstadoException(
                    "produto_com_movimentacao",
                    "O produto já foi utilizado em notas fiscais e não pode ser excluído.");

            contexto.Produtos.Remove(produto);
            await contexto.SaveChangesAsync(ct);

            return Results.NoContent();
        });

        return app;
    }
}
