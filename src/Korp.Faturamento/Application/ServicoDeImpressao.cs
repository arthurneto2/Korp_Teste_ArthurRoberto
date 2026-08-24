using System.Runtime.ExceptionServices;
using System.Text.Json;
using Korp.Compartilhado.Excecoes;
using Korp.Faturamento.Domain;
using Korp.Faturamento.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Korp.Faturamento.Application;

/// <summary>
/// O coração do sistema: orquestra a transação distribuída entre Faturamento e
/// Estoque. Não existe transação ACID entre bancos separados, então a
/// consistência vem de três mecanismos combinados — um comando idempotente,
/// retentativa apenas de falha transitória, e compensação explícita quando
/// o débito já ocorreu mas o fechamento não pôde ser concluído.
/// </summary>
public sealed class ServicoDeImpressao(
    FaturamentoDbContext contexto,
    ClienteDeEstoque estoque,
    ILogger<ServicoDeImpressao> logger)
{
    public async Task<ImpressaoResposta> Imprimir(
        Guid notaId, string idempotencyKey, CancellationToken ct)
    {
        // 1. A chave já foi usada? Devolve a resposta original, sem efeito novo.
        var comandoExistente = await contexto.Comandos
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.IdempotencyKey == idempotencyKey, ct);

        if (comandoExistente is not null)
            return ReaproveitarResposta(comandoExistente, idempotencyKey);

        // 2. A nota precisa estar Aberta. A própria entidade decide isso.
        var nota = await contexto.Notas.Include(n => n.Itens)
            .SingleOrDefaultAsync(n => n.Id == notaId, ct)
            ?? throw new RecursoNaoEncontradoException("Nota fiscal", notaId);

        nota.IniciarImpressao();   // Aberta → Processando (lança 409 se não puder)

        var comando = ComandoDeImpressao.Iniciar(idempotencyKey, nota.Id);
        contexto.Comandos.Add(comando);

        // A colisão é tratada fora do catch: C# não permite await em filtro de
        // catch, e só uma consulta ao banco distingue "chave duplicada" de
        // qualquer outra falha de escrita.
        DbUpdateException? falhaDeEscrita = null;
        try
        {
            await contexto.SaveChangesAsync(ct);
        }
        catch (DbUpdateException excecao)
        {
            falhaDeEscrita = excecao;
        }

        if (falhaDeEscrita is not null)
        {
            if (!await ChaveJaExiste(idempotencyKey, ct))
                ExceptionDispatchInfo.Capture(falhaDeEscrita).Throw();

            // Duas requisições com a mesma chave em paralelo: a outra venceu.
            contexto.ChangeTracker.Clear();
            var vencedor = await contexto.Comandos.AsNoTracking()
                .SingleAsync(c => c.IdempotencyKey == idempotencyKey, ct);
            return ReaproveitarResposta(vencedor, idempotencyKey);
        }

        // 3. Debita o estoque. O Polly já retentou falhas transitórias aqui dentro.
        try
        {
            var reserva = await estoque.Reservar(
                idempotencyKey,
                new ReservaRequisicao(
                    nota.Id,
                    nota.Itens.Select(i => new ItemDeReservaRequisicao(i.ProdutoId, i.Quantidade)).ToList()),
                ct);

            logger.LogInformation(
                "Estoque debitado para a nota {Numero} (reaproveitada: {Reaproveitada}).",
                nota.Numero, reserva.Reaproveitada);
        }
        catch (ExcecaoDeDominio excecao)
        {
            // 4. Falhou. Devolve a nota para Aberta e compensa o que houver.
            await Compensar(nota, comando, idempotencyKey, excecao, ct);
            throw;
        }

        // 5. Fecha a nota.
        nota.ConcluirImpressao();

        var resposta = new ImpressaoResposta(
            nota.Id, nota.Numero, nota.Status.ToString(), nota.ImpressaEm!.Value, Reaproveitada: false);

        var comandoRastreado = await contexto.Comandos
            .SingleAsync(c => c.IdempotencyKey == idempotencyKey, ct);
        comandoRastreado.Concluir(JsonSerializer.Serialize(resposta));

        await contexto.SaveChangesAsync(ct);

        logger.LogInformation("Nota {Numero} impressa e fechada.", nota.Numero);
        return resposta;
    }

    /// <summary>
    /// Compensação. A ordem importa: primeiro devolvemos a nota ao estado
    /// anterior no nosso banco, depois pedimos o estorno ao Estoque. Se o
    /// estorno falhar, o log registra a inconsistência para reconciliação —
    /// e o usuário ainda recebe o erro original, que é o que ele precisa ver.
    /// </summary>
    private async Task Compensar(
        NotaFiscal nota, ComandoDeImpressao comando,
        string idempotencyKey, ExcecaoDeDominio causa, CancellationToken ct)
    {
        logger.LogWarning(
            "Impressão da nota {Numero} falhou ({Codigo}). Revertendo para Aberta.",
            nota.Numero, causa.Codigo);

        nota.ReverterImpressao();

        var comandoRastreado = await contexto.Comandos
            .SingleAsync(c => c.IdempotencyKey == idempotencyKey, ct);
        comandoRastreado.Falhar(JsonSerializer.Serialize(new
        {
            codigo = causa.Codigo, mensagem = causa.Message
        }));

        await contexto.SaveChangesAsync(ct);

        // Só faz sentido estornar se o débito pode ter ocorrido. Saldo
        // insuficiente significa que nada foi debitado.
        if (causa is not SaldoInsuficienteNoEstoqueException)
            await estoque.CancelarReserva(idempotencyKey, ct);
    }

    private async Task<bool> ChaveJaExiste(string idempotencyKey, CancellationToken ct) =>
        await contexto.Comandos.AsNoTracking()
            .AnyAsync(c => c.IdempotencyKey == idempotencyKey, ct);

    private ImpressaoResposta ReaproveitarResposta(ComandoDeImpressao comando, string chave)
    {
        logger.LogInformation("Comando de impressão {Chave} reaproveitado.", chave);

        if (comando.Status == StatusDoComando.Concluido && comando.RespostaJson is not null)
        {
            var original = JsonSerializer.Deserialize<ImpressaoResposta>(comando.RespostaJson)!;
            return original with { Reaproveitada = true };
        }

        if (comando.Status == StatusDoComando.Processando)
            throw new ConflitoDeEstadoException(
                "impressao_em_andamento",
                "Uma impressão com esta chave já está em andamento.");

        throw new ConflitoDeEstadoException(
            "impressao_falhou_anteriormente",
            "A impressão com esta chave falhou. Gere uma nova tentativa.");
    }
}
