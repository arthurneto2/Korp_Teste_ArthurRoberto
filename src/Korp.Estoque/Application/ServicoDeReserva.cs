using Korp.Compartilhado.Excecoes;
using Korp.Estoque.Domain;
using Korp.Estoque.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Korp.Estoque.Application;

public sealed class ServicoDeReserva(EstoqueDbContext contexto, ILogger<ServicoDeReserva> logger)
{
    private const int TentativasPorConflito = 3;

    /// <summary>
    /// Debita o saldo dos produtos de uma nota, em uma única transação.
    /// Idempotente pela chave: a segunda chamada com a mesma chave devolve o
    /// resultado da primeira sem debitar de novo.
    /// </summary>
    public async Task<ReservaResposta> Reservar(
        string idempotencyKey, ReservaRequisicao requisicao, CancellationToken ct)
    {
        // Caminho rápido: a reserva já foi processada antes.
        var jaProcessada = await ReconstruirSeExistir(idempotencyKey, ct);
        if (jaProcessada is not null)
        {
            logger.LogInformation(
                "Reserva {Chave} reaproveitada — nenhum débito aplicado.", idempotencyKey);
            return jaProcessada;
        }

        for (var tentativa = 1; ; tentativa++)
        {
            try
            {
                return await ExecutarDebito(idempotencyKey, requisicao, ct);
            }
            catch (DbUpdateConcurrencyException) when (tentativa < TentativasPorConflito)
            {
                // Requisito opcional (a): outra transação alterou o produto entre
                // a leitura e a gravação. Descarta o estado local e refaz a
                // leitura — na próxima volta o saldo já reflete o concorrente.
                logger.LogWarning(
                    "Conflito de concorrência na reserva {Chave}, tentativa {Tentativa}.",
                    idempotencyKey, tentativa);
                contexto.ChangeTracker.Clear();
            }
            catch (DbUpdateException excecao) when (EhViolacaoDeChaveDeIdempotencia(excecao))
            {
                // Duas requisições com a mesma chave chegaram em paralelo: a
                // outra venceu. O índice UNIQUE é o árbitro.
                contexto.ChangeTracker.Clear();
                return await ReconstruirSeExistir(idempotencyKey, ct)
                    ?? throw new ConflitoDeEstadoException(
                        "reserva_em_andamento",
                        "Uma reserva com a mesma chave está sendo processada.");
            }
        }
    }

    private async Task<ReservaResposta> ExecutarDebito(
        string idempotencyKey, ReservaRequisicao requisicao, CancellationToken ct)
    {
        await using var transacao = await contexto.Database.BeginTransactionAsync(ct);

        var ids = requisicao.Itens.Select(i => i.ProdutoId).ToList();
        var produtos = await contexto.Produtos.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        var itens = new List<ItemDeReservaResposta>();
        foreach (var item in requisicao.Itens)
        {
            if (!produtos.TryGetValue(item.ProdutoId, out var produto))
                throw new RecursoNaoEncontradoException("Produto", item.ProdutoId);

            produto.Debitar(item.Quantidade);   // lança SaldoInsuficienteException (422)

            contexto.Movimentacoes.Add(MovimentacaoEstoque.Debito(
                produto.Id, item.Quantidade, idempotencyKey, requisicao.NotaFiscalId));

            itens.Add(new ItemDeReservaResposta(
                produto.Id, produto.Codigo, item.Quantidade, produto.Saldo));
        }

        await contexto.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);

        return new ReservaResposta(idempotencyKey, requisicao.NotaFiscalId, itens, Reaproveitada: false);
    }

    private async Task<ReservaResposta?> ReconstruirSeExistir(string idempotencyKey, CancellationToken ct)
    {
        // LINQ com join: reconstitui a resposta original a partir das
        // movimentações já gravadas, sem repetir efeito colateral algum.
        var itens = await (
            from movimentacao in contexto.Movimentacoes.AsNoTracking()
            join produto in contexto.Produtos.AsNoTracking()
                on movimentacao.ProdutoId equals produto.Id
            where movimentacao.IdempotencyKey == idempotencyKey
                  && movimentacao.Tipo == TipoDeMovimentacao.Debito
            select new
            {
                movimentacao.NotaFiscalId,
                Item = new ItemDeReservaResposta(
                    produto.Id, produto.Codigo, movimentacao.Quantidade, produto.Saldo)
            }).ToListAsync(ct);

        if (itens.Count == 0) return null;

        return new ReservaResposta(
            idempotencyKey,
            itens[0].NotaFiscalId,
            itens.Select(i => i.Item).ToList(),
            Reaproveitada: true);
    }

    private static bool EhViolacaoDeChaveDeIdempotencia(DbUpdateException excecao) =>
        excecao.InnerException is Npgsql.PostgresException { SqlState: "23505" } postgres
        && postgres.ConstraintName == "ix_movimentacoes_idempotency_key";
}
