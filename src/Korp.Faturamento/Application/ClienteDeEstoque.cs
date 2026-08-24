using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Korp.Compartilhado.Excecoes;
using Korp.Compartilhado.Observabilidade;
using Korp.Faturamento.Domain;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace Korp.Faturamento.Application;

/// <summary>
/// Única fronteira do Faturamento com o Estoque. Traduz o protocolo HTTP em
/// exceções de domínio, o que mantém o resto do serviço ignorante de status
/// codes e formatos de resposta alheios.
/// </summary>
public sealed class ClienteDeEstoque(
    HttpClient http, IHttpClientFactory fabricaDeClientes, ILogger<ClienteDeEstoque> logger)
{
    public const string HeaderIdempotencia = "Idempotency-Key";
    public const string ClienteDeCompensacao = "estoque-compensacao";

    public async Task<ProdutoDoEstoque> ObterProduto(Guid produtoId, CancellationToken ct)
    {
        try
        {
            var resposta = await http.GetAsync($"/produtos/{produtoId}", ct);

            if (resposta.StatusCode == HttpStatusCode.NotFound)
                throw new RecursoNaoEncontradoException("Produto", produtoId);

            resposta.EnsureSuccessStatusCode();
            return (await resposta.Content.ReadFromJsonAsync<ProdutoDoEstoque>(ct))!;
        }
        catch (Exception excecao) when (EhFalhaDeComunicacao(excecao))
        {
            throw new EstoqueIndisponivelException(
                "Não foi possível consultar o produto.", excecao);
        }
    }

    public async Task<ReservaResposta> Reservar(
        string idempotencyKey, ReservaRequisicao requisicao, CancellationToken ct)
    {
        var mensagem = new HttpRequestMessage(HttpMethod.Post, "/reservas")
        {
            Content = JsonContent.Create(requisicao)
        };
        mensagem.Headers.Add(HeaderIdempotencia, idempotencyKey);

        HttpResponseMessage resposta;
        try
        {
            resposta = await http.SendAsync(mensagem, ct);
        }
        catch (Exception excecao) when (EhFalhaDeComunicacao(excecao))
        {
            logger.LogError(excecao, "Falha de comunicação ao reservar {Chave}.", idempotencyKey);
            throw new EstoqueIndisponivelException("A reserva de saldo não pôde ser enviada.", excecao);
        }

        if (resposta.IsSuccessStatusCode)
            return (await resposta.Content.ReadFromJsonAsync<ReservaResposta>(ct))!;

        await TraduzirErro(resposta, ct);
        throw new UnreachableException();
    }

    public async Task CancelarReserva(string idempotencyKey, CancellationToken ct)
    {
        // A compensação não passa pelo circuit breaker: ela existe exatamente
        // para o cenário em que o Estoque acabou de falhar, e o circuito estaria
        // aberto justamente aí. Desistir do estorno deixaria uma reserva órfã.
        var clienteDeCompensacao = fabricaDeClientes.CreateClient(ClienteDeCompensacao);

        try
        {
            var resposta = await clienteDeCompensacao.DeleteAsync($"/reservas/{idempotencyKey}", ct);
            resposta.EnsureSuccessStatusCode();
            logger.LogInformation("Reserva {Chave} compensada no estoque.", idempotencyKey);
        }
        catch (Exception excecao) when (EhFalhaDeComunicacao(excecao))
        {
            // A compensação é best-effort: se ela falhar, a reserva fica órfã e
            // é registrada em log para reconciliação. Não faz sentido derrubar
            // a resposta ao usuário por causa disso — o erro original já é o
            // que ele precisa ver.
            logger.LogError(excecao,
                "Não foi possível compensar a reserva {Chave}. Requer reconciliação manual.",
                idempotencyKey);
        }
    }

    /// <summary>Converte a resposta de erro do Estoque na exceção equivalente.</summary>
    private static async Task TraduzirErro(HttpResponseMessage resposta, CancellationToken ct)
    {
        var corpo = await LerProblemDetails(resposta, ct);
        var codigo = corpo.TryGetProperty("codigo", out var c) ? c.GetString() : null;
        var detalhe = corpo.TryGetProperty("detail", out var d)
            ? d.GetString() ?? "" : "O estoque recusou a operação.";

        throw (int)resposta.StatusCode switch
        {
            422 when codigo == "saldo_insuficiente" => new SaldoInsuficienteNoEstoqueException(
                detalhe,
                corpo.TryGetProperty("disponivel", out var disp) ? disp.GetInt32() : null,
                corpo.TryGetProperty("solicitado", out var sol) ? sol.GetInt32() : null),

            404 => new RecursoNaoEncontradoException("Produto no estoque", detalhe),
            409 => new ConflitoDeEstadoException(codigo ?? "conflito_no_estoque", detalhe),
            400 => new ValidacaoDeDominioException(detalhe),

            // 5xx que sobreviveu a todas as retentativas do Polly.
            _ => new EstoqueIndisponivelException(detalhe)
        };
    }

    private static async Task<JsonElement> LerProblemDetails(
        HttpResponseMessage resposta, CancellationToken ct)
    {
        try
        {
            return await resposta.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
        catch
        {
            return JsonDocument.Parse("{}").RootElement;
        }
    }

    /// <summary>
    /// Falha de comunicação, e não resposta do Estoque. Inclui o que o Polly
    /// rejeita sem chegar à rede — circuito aberto e timeout por tentativa —,
    /// que sem isto escapariam como 500 em vez do 503 correto.
    /// </summary>
    private static bool EhFalhaDeComunicacao(Exception excecao) =>
        excecao is HttpRequestException or TaskCanceledException or TimeoutException
            or ExecutionRejectedException;
}

public static class RegistroDoClienteDeEstoque
{
    public static IServiceCollection AddClienteDeEstoque(
        this IServiceCollection services, IConfiguration configuracao)
    {
        var endereco = configuracao["Servicos:Estoque"]
            ?? throw new InvalidOperationException("Servicos:Estoque não configurado.");

        services.AddTransient<PropagadorDeCorrelationId>();

        // Pipeline da compensação: retenta falha transitória, mas sem circuit
        // breaker — ver ClienteDeEstoque.CancelarReserva.
        services.AddHttpClient(ClienteDeEstoque.ClienteDeCompensacao, cliente =>
        {
            cliente.BaseAddress = new Uri(endereco);
            cliente.Timeout = TimeSpan.FromSeconds(30);
        })
        .AddHttpMessageHandler<PropagadorDeCorrelationId>()
        .AddResilienceHandler("estoque-compensacao", construtor =>
        {
            construtor.AddTimeout(TimeSpan.FromSeconds(5));
            construtor.AddRetry(RetentativaDeFalhaTransitoria());
        });

        services.AddHttpClient<ClienteDeEstoque>(cliente =>
        {
            cliente.BaseAddress = new Uri(endereco);
            cliente.Timeout = TimeSpan.FromSeconds(30);
        })
        .AddHttpMessageHandler<PropagadorDeCorrelationId>()
        .AddResilienceHandler("estoque", construtor =>
        {
            // Timeout por tentativa, menor que o timeout total do HttpClient.
            construtor.AddTimeout(TimeSpan.FromSeconds(5));

            construtor.AddRetry(RetentativaDeFalhaTransitoria());

            // Circuit breaker: se o Estoque está fora, para de martelá-lo e
            // falha rápido, devolvendo o erro ao usuário sem esperar o timeout.
            construtor.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                FailureRatio = 0.5,
                SamplingDuration = TimeSpan.FromSeconds(30),
                MinimumThroughput = 5,
                BreakDuration = TimeSpan.FromSeconds(15)
            });
        });

        return services;
    }

    /// <summary>
    /// O ponto central do requisito obrigatório 2: só falha transitória é
    /// retentada. 422 e 409 passam direto — retentar um erro de negócio
    /// desperdiça tempo e piora a experiência.
    /// </summary>
    private static HttpRetryStrategyOptions RetentativaDeFalhaTransitoria() => new()
    {
        MaxRetryAttempts = 3,
        BackoffType = DelayBackoffType.Exponential,
        UseJitter = true,
        Delay = TimeSpan.FromMilliseconds(300),

        ShouldHandle = argumentos => ValueTask.FromResult(
            argumentos.Outcome.Exception is HttpRequestException or TimeoutException
            || argumentos.Outcome.Result is { StatusCode:
                HttpStatusCode.RequestTimeout or
                HttpStatusCode.TooManyRequests or
                HttpStatusCode.InternalServerError or
                HttpStatusCode.BadGateway or
                HttpStatusCode.ServiceUnavailable or
                HttpStatusCode.GatewayTimeout })
    };
}

/// <summary>
/// Repassa o X-Correlation-Id para o Estoque, permitindo seguir uma impressão
/// nos logs dos dois serviços.
/// </summary>
public sealed class PropagadorDeCorrelationId(IHttpContextAccessor acessor) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage requisicao, CancellationToken ct)
    {
        var correlationId = acessor.HttpContext?.TraceIdentifier;
        if (!string.IsNullOrWhiteSpace(correlationId))
            requisicao.Headers.TryAddWithoutValidation(
                MiddlewareDeCorrelationId.Header, correlationId);

        return base.SendAsync(requisicao, ct);
    }
}
