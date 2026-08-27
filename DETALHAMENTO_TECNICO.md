# Detalhamento Técnico

Sistema de emissão de notas fiscais — teste prático Korp
**Arthur Roberto de Paula Neto**

Este documento descreve o que cada camada do sistema implementa, como os dados
atravessam o sistema de ponta a ponta, e responde ao questionário do enunciado.

Para subir o sistema e ver a lista de requisitos atendidos, veja o
[README](README.md).

---

## Índice

1. [Introdução — o que o sistema resolve](#1-introdução--o-que-o-sistema-resolve)
2. [Visão geral da arquitetura](#2-visão-geral-da-arquitetura)
3. [As camadas, uma a uma](#3-as-camadas-uma-a-uma)
4. [Fluxo de dados](#4-fluxo-de-dados)
5. [Modelo de dados](#5-modelo-de-dados)
6. [Respostas ao questionário do desafio](#6-respostas-ao-questionário-do-desafio)
7. [Estratégia de testes](#7-estratégia-de-testes)
8. [Decisões, desvios e o que ficou de fora](#8-decisões-desvios-e-o-que-ficou-de-fora)

---

## 1. Introdução — o que o sistema resolve

### O problema de negócio

Uma nota fiscal é um documento que declara a saída de mercadoria. Emitir a nota
e baixar o estoque são **duas faces do mesmo fato**: se a nota fecha e o saldo
não baixa, o estoque mente; se o saldo baixa e a nota não fecha, a mercadoria
sumiu sem documento.

O enunciado pede exatamente isso:

> Ao clicar no botão, exibir indicador de processamento; após finalização,
> atualizar o status da nota para Fechada; não permitir a impressão de notas com
> status diferente de Aberta; atualizar o saldo dos produtos conforme a
> quantidade utilizada na nota. Exemplo: saldo anterior = 10; nota utiliza 2
> unidades → novo saldo = 8.

### O problema técnico

Se isso fosse uma aplicação monolítica com um banco só, a solução caberia em
cinco linhas dentro de uma transação. Mas o requisito obrigatório 1 exige
**microsserviços separados** — Estoque e Faturamento — e a decisão de dar a cada
um o **seu próprio banco** transforma a operação numa escrita distribuída:

```
BEGIN                       ─┐
  UPDATE notas SET fechada   │  banco do Faturamento
COMMIT                      ─┘

BEGIN                       ─┐
  UPDATE produtos SET saldo  │  banco do Estoque
COMMIT                      ─┘
```

Não existe `BEGIN` que abrace as duas. Entre um `COMMIT` e o outro cabem: uma
queda de rede, um container reiniciando, um timeout, um duplo clique do usuário,
outra nota disputando o mesmo produto.

### Como o sistema resolve

O sistema **não tenta simular uma transação distribuída**. Ele assume que a
falha vai acontecer no meio e monta três mecanismos que, juntos, garantem que o
resultado final é sempre correto:

| Mecanismo | Pergunta que responde | Onde vive |
|---|---|---|
| **Comando idempotente** | "Essa tentativa já foi executada?" | `comandos_impressao` (PK = chave) e `ix_movimentacoes_idempotency_key` (UNIQUE) |
| **Retentativa seletiva** | "Vale a pena tentar de novo?" | Pipeline Polly no `ClienteDeEstoque` |
| **Compensação explícita** | "O que já foi feito precisa ser desfeito?" | `ServicoDeImpressao.Compensar` → `DELETE /reservas/{chave}` |

E mais um, para o caso de duas notas legítimas disputando o mesmo saldo:

| **Concorrência otimista** | "Alguém mexeu nisto enquanto eu lia?" | `xmin` como row version + retentativa em `ServicoDeReserva` |

A propriedade que o sistema garante é: **o saldo nunca é debitado sem que exista
uma nota fechada correspondente, e nunca é debitado duas vezes pela mesma nota.**
Ou a impressão inteira acontece, ou nada dela acontece — e o usuário sempre
recebe uma mensagem que diz se vale a pena tentar de novo.

Três princípios atravessam o código inteiro:

1. **A garantia é do banco, não do `if`.** Idempotência é índice UNIQUE.
   Concorrência é `xmin`. Saldo não-negativo é CHECK constraint. Numeração
   sequencial é SEQUENCE. Nenhuma dessas invariantes depende de a aplicação
   lembrar de verificar.
2. **A entidade decide, o middleware traduz.** Não há um único `try/catch` nos
   endpoints. `NotaFiscal.IniciarImpressao()` lança se a nota não estiver
   Aberta; um middleware transforma a exceção em `ProblemDetails` 409. A regra
   fica em um lugar só.
3. **Erro transitório e erro de negócio são coisas diferentes.** 503 significa
   "tente de novo". 422 significa "não adianta". Essa distinção atravessa o
   Polly, o middleware, o interceptor do Angular e a mensagem na tela.

---

## 2. Visão geral da arquitetura

```
                        ┌──────────────────────────┐
                        │  Angular 22 (nginx :4200)│
                        └────────────┬─────────────┘
                                     │ /api/**
                        ┌────────────▼─────────────┐
                        │   Gateway YARP  :8080    │
                        └──────┬─────────────┬─────┘
              ┌────────────────▼───┐   ┌─────▼──────────────────┐
              │  Korp.Estoque      │◄──┤  Korp.Faturamento      │
              │  :5001             │HTTP│  :5002                │
              └────────┬───────────┘   └───────────┬────────────┘
              ┌────────▼───────────┐   ┌───────────▼────────────┐
              │ PostgreSQL :5433   │   │  PostgreSQL :5434      │
              └────────────────────┘   └────────────────────────┘
```

Seis containers. Duas decisões de fronteira valem registro:

**Por que dois bancos e não dois esquemas.** Compartilhar a instância seria
tecnicamente possível e tornaria tudo mais fácil — uma transação resolveria o
problema inteiro. Mas aí os requisitos obrigatório 2 (falha) e opcional (c)
(idempotência) viravam decoração, porque não haveria nada de verdade para
tratar. Bancos separados é o que torna o exercício real.

**Por que HTTP síncrono e não fila.** Mensageria daria desacoplamento e
resiliência melhores. Mas o enunciado pede que o usuário veja o resultado da
impressão **enquanto o spinner gira**: o botão precisa saber, naquela requisição,
se a nota fechou. Consistência eventual entregaria "recebemos seu pedido", que
não é o que a tela promete.

**Por que um gateway.** O frontend fala com uma origem só (`/api/**`). Sem ele,
o Angular precisaria conhecer duas URLs, e cada serviço precisaria de política
de CORS própria. O YARP também é o ponto natural para autenticação e rate
limiting caso o sistema evoluísse.

---

## 3. As camadas, uma a uma

O backend segue uma estratificação clássica em cada serviço — `Domain`,
`Application`, `Infrastructure`, `Api` — com dependências apontando sempre para
dentro: a Api conhece a Application, que conhece o Domain; o Domain não conhece
ninguém.

### 3.1 `Korp.Compartilhado` — o contrato transversal

A única biblioteca compartilhada entre os serviços. Contém **três coisas, e
nada além** — deliberadamente, porque uma biblioteca compartilhada gorda
reacopla microsserviços pela porta dos fundos.

| Arquivo | O que implementa |
|---|---|
| `Excecoes/ExcecaoDeDominio.cs` | Base abstrata de toda decisão do domínio: carrega um `Codigo` (string estável para o frontend) e um `StatusHttp`. Derivadas concretas: `ValidacaoDeDominioException` (400), `RecursoNaoEncontradoException` (404), `ConflitoDeEstadoException` (409) e `ValidacaoDeDominioExceptionComCodigo` (400 com código próprio). |
| `Erros/MiddlewareDeErro.cs` | Ponto **único** de tradução exceção → HTTP. Monta o `ProblemDetails` (RFC 7807), promove por reflexão as propriedades da exceção a campos do payload (`disponivel`, `solicitado`, `produtoId`…) e escolhe o nível de log: `LogError` para 5xx, `LogWarning` para erro de negócio. |
| `Observabilidade/MiddlewareDeCorrelationId.cs` | Lê ou cria o `X-Correlation-Id`, grava em `HttpContext.TraceIdentifier`, ecoa na resposta e abre um escopo de log do Serilog com ele. É o que permite seguir uma impressão nos logs dos dois serviços. |

Detalhe que custou um bug: o middleware **exclui propriedades do tipo
`Exception`** ao serializar. `EstoqueIndisponivelException` guarda a exceção
interna para diagnóstico, e tentar serializá-la derrubava o próprio handler de
erro — a requisição morria sem resposta em vez de devolver 503.

### 3.2 `Korp.Estoque` — a autoridade sobre o saldo

Nenhum outro serviço escreve na tabela `produtos`. O Faturamento só pede.

#### `Domain/`

| Tipo | O que implementa |
|---|---|
| `Produto` | Entidade com setters privados. `Criar` normaliza o código (trim + upper) e valida; `Debitar` lança `SaldoInsuficienteException` se a quantidade excede o saldo; `Creditar` estorna. **Toda mudança de saldo passa por um desses dois métodos** — não existe `produto.Saldo = x` em lugar nenhum. |
| `MovimentacaoEstoque` | Registro **imutável** de cada alteração de saldo, com tipo (Débito/Crédito), a `IdempotencyKey` e a nota que a originou. É o ledger que permite reconstruir a resposta de uma reserva repetida sem reexecutá-la, e é onde mora o índice UNIQUE da idempotência. |
| `SaldoInsuficienteException` | 422 com os números do conflito (`Disponivel`, `Solicitado`) como propriedades — que o middleware promove a campos do JSON, e o frontend usa para montar a mensagem. **Não é retentável**: a requisição está correta, o estado é que não permite. |

Os IDs são `Guid.CreateVersion7()` — UUID v7 é ordenado por tempo, o que dá
localidade de índice muito melhor que o v4 aleatório em uma PK.

#### `Application/`

`ServicoDeReserva` é o único lugar do sistema que debita saldo. Ele implementa,
em três camadas de defesa:

```csharp
// 1. Caminho rápido: essa chave já foi processada? Devolve o resultado original.
var jaProcessada = await ReconstruirSeExistir(idempotencyKey, ct);
if (jaProcessada is not null) return jaProcessada;

for (var tentativa = 1; ; tentativa++)
{
    try { return await ExecutarDebito(idempotencyKey, requisicao, ct); }

    // 2. Concorrência: outra transação mexeu no produto entre a leitura e a
    //    gravação. Descarta o estado local e relê — opcional (a).
    catch (DbUpdateConcurrencyException) when (tentativa < TentativasPorConflito)
    { contexto.ChangeTracker.Clear(); }

    // 3. Corrida de idempotência: duas requisições com a mesma chave em
    //    paralelo. O índice UNIQUE é o árbitro — opcional (c).
    catch (DbUpdateException e) when (EhViolacaoDeChaveDeIdempotencia(e))
    { contexto.ChangeTracker.Clear();
      return await ReconstruirSeExistir(idempotencyKey, ct) ?? throw …; }
}
```

`Cancelar` é a compensação, também idempotente: grava o crédito com a chave
sufixada `:estorno` — que não colide com o UNIQUE do débito — e verifica esse
sufixo antes de estornar. Chamar duas vezes credita uma vez só. Chamar para uma
chave inexistente é `204 No Content`, não erro: compensar o que nunca aconteceu
é sucesso.

Também aqui: `Validadores.cs` (FluentValidation — formato da entrada) e
`Dtos.cs`, com `ProjecoesDeProduto.ProjetarParaResposta()`, a projeção LINQ que
evita materializar a entidade inteira nas listagens.

#### `Infrastructure/`

| Arquivo | O que implementa |
|---|---|
| `EstoqueDbContext` | `DbSet`s e a convenção de nomes: todas as colunas viram `snake_case`, padrão do PostgreSQL. |
| `ProdutoConfiguracao` | Índice UNIQUE em `codigo`; **CHECK constraint `saldo >= 0`** (a última linha de defesa, abaixo até do domínio); e `Property<uint>("xmin").IsRowVersion()` — a coluna de sistema do PostgreSQL virando token de concorrência otimista, **sem coluna extra na tabela**. |
| `MovimentacaoConfiguracao` | O índice UNIQUE **composto** `(idempotency_key, produto_id)`. Composto porque uma reserva gera uma movimentação **por produto** — a unicidade é do par, não da chave sozinha. |
| `Migrations/` | Migração inicial, aplicada automaticamente no startup. |

#### `Api/`

Minimal APIs agrupadas por recurso. `EndpointsDeProduto` (CRUD, listagem
paginada com busca `ILIKE`) e `EndpointsDeReserva` (`POST /reservas` e
`DELETE /reservas/{chave}` — a API interna que o Faturamento consome).

**Nenhum endpoint tem `try/catch`.** Eles validam, chamam e devolvem; o
middleware cuida do resto.

### 3.3 `Korp.Faturamento` — o orquestrador

#### `Domain/`

| Tipo | O que implementa |
|---|---|
| `NotaFiscal` | Agregado com a máquina de estados `Aberta → Processando → Fechada`, e o caminho de volta `Processando → Aberta` para a compensação. A coleção de itens é encapsulada (`IReadOnlyList` para fora, `List` privada por dentro). `ExigirAberta()` centraliza a regra que o enunciado pede: *"não permitir a impressão de notas com status diferente de Aberta"*. |
| `ItemDeNota` | **Snapshot** do produto: guarda código e descrição no momento da emissão. Um documento fiscal não pode mudar de conteúdo porque alguém renomeou o produto depois — e isso também evita uma chamada ao Estoque só para exibir a nota. |
| `ComandoDeImpressao` | O ledger de idempotência. A chave **é** a PK, e o registro guarda o `RespostaJson` da execução original, em `jsonb`. Estados: `Processando`, `Concluido`, `Falhou`. |
| `EstoqueIndisponivelException` | 503 — **retentável**. |
| `SaldoInsuficienteNoEstoqueException` | 422 — **não retentável**. |

O estado `Processando` existe justamente porque a operação atravessa a rede: ele
marca a janela em que o débito pode já ter ocorrido mas a nota ainda não fechou.

#### `Application/`

**`ServicoDeImpressao`** — o coração do sistema. Os cinco passos:

1. Chave já usada? Devolve a resposta original (`Reaproveitada: true`).
2. Carrega a nota e chama `IniciarImpressao()` — `Aberta → Processando`,
   ou 409.
3. Grava o comando. Se der violação de chave, foi corrida entre duas
   requisições paralelas: a outra venceu, devolve o resultado dela.
4. Chama o Estoque. Se falhar → **compensa** e propaga o erro.
5. `ConcluirImpressao()`, grava a resposta no comando, `SaveChanges`.

A compensação tem uma ordem deliberada: **primeiro** devolve a nota para Aberta
no banco local, **depois** pede o estorno ao Estoque. Assim o estado local fica
correto mesmo se o estorno falhar — e nesse caso o log registra a reserva órfã
para reconciliação, sem sequestrar a resposta ao usuário, que precisa ver o erro
original.

E uma verificação que parece detalhe e não é:

```csharp
// Só faz sentido estornar se o débito pode ter ocorrido.
// Saldo insuficiente significa que nada foi debitado.
if (causa is not SaldoInsuficienteNoEstoqueException)
    await estoque.CancelarReserva(idempotencyKey, ct);
```

**`ClienteDeEstoque`** — a única fronteira com o outro serviço. Traduz HTTP em
exceções de domínio, o que mantém o resto do Faturamento ignorante de status
codes alheios. Registra **dois** clientes HTTP:

| Cliente | Pipeline | Por quê |
|---|---|---|
| `ClienteDeEstoque` (típico) | timeout 5s por tentativa → retry (3×, exponencial com jitter) → circuit breaker (50% de falha em 30s, abre por 15s) | Operação normal: falha rápido quando o Estoque está fora, em vez de martelá-lo |
| `estoque-compensacao` | timeout 5s → retry, **sem circuit breaker** | A compensação existe exatamente para o cenário em que o Estoque acabou de falhar — o disjuntor estaria aberto justamente aí, e desistir do estorno deixaria uma reserva órfã |

Esse segundo cliente foi consequência de um bug real: a compensação passava pelo
circuito que acabara de abrir, e o estorno **nunca saía**.

O predicado de retentativa é o coração do requisito obrigatório 2:

```csharp
ShouldHandle = a => ValueTask.FromResult(
    a.Outcome.Exception is HttpRequestException or TimeoutException
    || a.Outcome.Result is { StatusCode: RequestTimeout or TooManyRequests
        or InternalServerError or BadGateway or ServiceUnavailable or GatewayTimeout });
```

422 e 409 não estão na lista. Retentar um erro de negócio desperdiça tempo do
usuário para chegar ao mesmo "não".

`PropagadorDeCorrelationId` é um `DelegatingHandler` que repassa o
`X-Correlation-Id` da requisição de entrada para a chamada de saída.

**`GeradorDePdf`** — QuestPDF, API fluente, sem template externo: A4, cabeçalho
com número e data, tabela de itens, rodapé com o total.

#### `Infrastructure/`

O destaque é `ProximoNumeroDeNota()`, que executa `SELECT nextval('seq_numero_nota')`
diretamente. **`MAX(numero) + 1` teria race condition** — duas notas criadas ao
mesmo tempo receberiam o mesmo número. A SEQUENCE do PostgreSQL é atômica por
construção, e há um teste (`Cem_leituras_paralelas_nao_podem_repetir_numero`)
que prova isso.

`ItemDeNotaConfiguracao` tem `Property(i => i.Id).ValueGeneratedNever()`, que
também nasceu de um bug: sem isso o EF assume PK gerada pelo banco e trata um
item novo, adicionado a uma nota já rastreada, como `UPDATE` de linha
inexistente.

#### `Api/`

`EndpointsDeNota`: CRUD de notas, `POST /notas/{id}/imprimir` (exige o header
`Idempotency-Key`) e `GET /notas/{id}/pdf` (só para notas Fechadas, servido
`inline` para abrir na aba em vez de baixar).

### 3.4 `Korp.Gateway` — porta única

Trinta linhas. YARP mapeando `/api/estoque/{**resto}` e
`/api/faturamento/{**resto}` para os serviços, com o prefixo removido pela
transformação de rota. Política de CORS liberando `localhost:4200` — necessária
apenas em desenvolvimento, porque em produção o nginx serve frontend e API na
mesma origem.

### 3.5 `frontend/` — Angular 22

Standalone components, **zoneless**, com `signal()` para estado local e RxJS
para assincronia. Sem NgModules, sem NgRx: o estado desta aplicação é local a
cada tela, e uma store global seria cerimônia sem contrapartida.

#### `nucleo/` — o que atravessa a aplicação

| Arquivo | O que implementa |
|---|---|
| `interceptor-de-correlation-id.ts` | Injeta `X-Correlation-Id: crypto.randomUUID()` em toda requisição. É a ponta inicial do rastro que atravessa gateway, Faturamento e Estoque. |
| `interceptor-de-carregamento.ts` | `finalize()` sobre um contador de requisições em voo, que alimenta a `mat-progress-bar` global. `finalize` e não `tap`: precisa disparar em sucesso **e** em erro, senão a barra fica presa para sempre. |
| `interceptor-de-erro.ts` | `catchError` traduzindo `HttpErrorResponse` em `ErroDaApi`. **Nenhum componente faz `catchError`** — todos recebem o erro já interpretado. |
| `erro-da-api.ts` | Espelho do `ProblemDetails` no cliente. Expõe `codigo`, `mensagem`, `status`, `correlationId`, e a propriedade `ehRetentavel` (503, 504 ou 0). Trata `status === 0` — o servidor inalcançável, que não tem corpo para ler. |
| `servico-de-carregamento.ts` | `signal` contador + `computed` derivado. Estado sem assincronia → signal, não Observable. |
| `servico-de-notificacao.ts` | `MatSnackBar`. A mensagem já vem pronta do backend; aqui só se decide a apresentação (erro retentável fica 8s na tela, não retentável 6s). |
| `paginador-em-portugues.ts` | `MatPaginatorIntl` traduzido, inclusive o texto que o leitor de tela anuncia. |

A ordem dos interceptors importa: correlation-id primeiro (entra na requisição),
erro por último (é o mais externo na volta da resposta).

#### `produtos/`

`PaginaDeProdutos` (tabela com `MatSort`, `MatPaginator` e busca reativa),
`DialogoDeProduto` (formulário reativo em `mat-dialog`; código e saldo
`disabled` na edição, porque saldo só muda por movimentação) e
`ServicoDeProdutos`.

#### `notas/`

| Componente | O que implementa |
|---|---|
| `PaginaDeNotas` | Lista com filtro por status via `mat-button-toggle`, link para o PDF, e atualização **da linha no lugar** após a impressão — sem recarregar a lista inteira. |
| `PaginaDeNota` | Formulário com `FormArray` tipado. Carrega catálogo e nota em paralelo com `forkJoin`, e tem um **modo degradado**: se o Estoque estiver fora, o `forkJoin` falha inteiro, mas a nota ainda é carregada sozinha. Sem isso, abrir uma nota existente durante a queda mostraria a tela de "Nova nota", o que é simplesmente falso. |
| `LinhaDeItem` | Componente de apresentação. Projeta o saldo resultante e avisa em vermelho se ficaria negativo — feedback antes do envio. |
| `BotaoDeImpressao` | O botão do enunciado: spinner embutido, desabilitado com tooltip explicativo quando a nota não está Aberta, e a política da chave de idempotência (abaixo). |

**A política da chave de idempotência.** É o achado mais sutil do projeto, e
não foi encontrado por teste — apareceu clicando no botão com o Estoque
derrubado:

```typescript
this.chaveDaTentativa ??= crypto.randomUUID();
…
error: (erro: ErroDaApi) => {
  // status 0 = a resposta nunca chegou. Só nesse caso a chave é mantida.
  if (erro.status !== 0) this.chaveDaTentativa = null;
}
```

A intuição inicial — "reenviar sempre a mesma chave na retentativa" — trava o
botão. Quando o Faturamento **responde** um erro, ele já compensou e encerrou
aquela tentativa: insistir na mesma chave devolve
`409 impressao_falhou_anteriormente` para sempre, até recarregar a página.

A chave só deve sobreviver quando a **resposta não chegou** (`status 0`), que é
o único caso em que o débito é genuinamente incerto. Toda tentativa nova ganha
chave nova.

### 3.6 `tests/` — 87 testes

Detalhado na [seção 7](#7-estratégia-de-testes).

---

## 4. Fluxo de dados

### 4.1 Impressão bem-sucedida — o caminho feliz

O fluxo que o enunciado descreve: saldo 10, nota usa 2, novo saldo 8.

```mermaid
sequenceDiagram
    autonumber
    participant U as Usuário
    participant A as Angular
    participant G as Gateway (YARP)
    participant F as Faturamento
    participant BF as Banco Faturamento
    participant E as Estoque
    participant BE as Banco Estoque

    U->>A: clica em Imprimir
    A->>A: chave = crypto.randomUUID()<br/>processando = true (spinner)
    A->>G: POST /api/faturamento/notas/{id}/imprimir<br/>Idempotency-Key, X-Correlation-Id
    G->>F: POST /notas/{id}/imprimir

    F->>BF: SELECT comandos_impressao WHERE chave = ?
    BF-->>F: vazio — primeira execução

    F->>BF: SELECT nota + itens
    F->>F: nota.IniciarImpressao()<br/>Aberta → Processando
    F->>BF: INSERT comando (Processando) + UPDATE nota

    F->>E: POST /reservas (Idempotency-Key, X-Correlation-Id)
    E->>BE: BEGIN
    E->>BE: SELECT produtos WHERE id IN (...)
    E->>E: produto.Debitar(2) → saldo 10 → 8
    E->>BE: UPDATE produtos ... WHERE xmin = ?<br/>INSERT movimentacoes (chave, produto)
    E->>BE: COMMIT
    E-->>F: 200 { itens, saldoResultante: 8 }

    F->>F: nota.ConcluirImpressao()<br/>Processando → Fechada
    F->>BF: UPDATE nota + comando (Concluido, respostaJson)
    F-->>G: 200 { numero, status: "Fechada", impressaEm }
    G-->>A: 200

    A->>A: processando = false, chave = null
    A->>U: status Fechada + "Saldos atualizados"
```

Os pontos de controle no caminho: **passo 5** (a idempotência), **passo 8** (a
regra de status), **passo 15** (`WHERE xmin = ?`, a concorrência) e o índice
UNIQUE no `INSERT movimentacoes`.

### 4.2 Falha depois do débito — a compensação

O cenário que o requisito obrigatório 2 pede. O Estoque debita, mas a resposta
não volta — ou volta um erro que impede o fechamento:

```mermaid
sequenceDiagram
    autonumber
    participant A as Angular
    participant F as Faturamento
    participant BF as Banco Faturamento
    participant E as Estoque
    participant BE as Banco Estoque

    A->>F: POST /notas/{id}/imprimir
    F->>BF: nota → Processando, comando → Processando

    F->>E: POST /reservas
    Note over F,E: Polly: timeout 5s por tentativa,<br/>3 retentativas exponenciais
    E--xF: sem resposta (container fora / timeout)

    Note over F: ExecutionRejectedException / TimeoutException<br/>→ EstoqueIndisponivelException (503)

    rect rgba(200,80,80,0.12)
    Note over F,BE: Compensação — ordem deliberada
    F->>F: nota.ReverterImpressao()<br/>Processando → Aberta
    F->>BF: UPDATE nota + comando (Falhou, motivo)
    F->>E: DELETE /reservas/{chave}<br/>(pipeline SEM circuit breaker)
    E->>BE: já existe "{chave}:estorno"? não
    E->>BE: SELECT débitos da chave
    E->>E: produto.Creditar(2) → saldo 8 → 10
    E->>BE: UPDATE produtos + INSERT crédito "{chave}:estorno"
    E-->>F: 204
    end

    F-->>A: 503 ProblemDetails<br/>{ codigo: "estoque_indisponivel", correlationId }
    A->>A: ErroDaApi.ehRetentavel = true<br/>chave preservada só se status === 0
    A->>A: snackbar: "O serviço de estoque está indisponível no momento."
```

Estado final: **nota Aberta, saldo 10, mensagem clara na tela**. Nada
intermediário sobreviveu.

Se a compensação também falhar, ela é registrada em log com a chave, para
reconciliação — e o usuário ainda recebe o erro original, que é o que ele
precisa ver.

### 4.3 Duplo clique — a idempotência em ação

```mermaid
sequenceDiagram
    participant A as Angular
    participant F as Faturamento
    participant BF as Banco Faturamento

    A->>F: POST /imprimir (chave K)  [1º clique]
    A->>F: POST /imprimir (chave K)  [2º clique, em paralelo]

    par requisição 1
        F->>BF: INSERT comando (K) ✓
        F->>F: debita estoque, fecha a nota
        F->>BF: UPDATE comando (K, Concluido, respostaJson)
        F-->>A: 200 { reaproveitada: false }
    and requisição 2
        F->>BF: INSERT comando (K) ✗ violação de PK
        F->>BF: SELECT comando WHERE chave = K
        BF-->>F: { Concluido, respostaJson }
        F-->>A: 200 { reaproveitada: true }
    end

    Note over A,BF: Duas respostas 200, um único débito.<br/>O banco arbitrou, não a aplicação.
```

Se a segunda requisição chegar enquanto a primeira ainda está `Processando`, a
resposta é `409 impressao_em_andamento` — recusa honesta, em vez de um segundo
débito.

### 4.4 Concorrência — duas notas, saldo 1

```mermaid
sequenceDiagram
    participant N1 as Nota A
    participant N2 as Nota B
    participant E as ServicoDeReserva
    participant BE as PostgreSQL

    par
        N1->>E: reservar 1 un. do produto P
        E->>BE: SELECT ... P (saldo 1, xmin = 100)
    and
        N2->>E: reservar 1 un. do produto P
        E->>BE: SELECT ... P (saldo 1, xmin = 100)
    end

    E->>BE: UPDATE produtos SET saldo=0 WHERE id=P AND xmin=100
    BE-->>E: 1 linha ✓ (COMMIT — xmin agora é 101)

    E->>BE: UPDATE produtos SET saldo=0 WHERE id=P AND xmin=100
    BE-->>E: 0 linhas → DbUpdateConcurrencyException

    Note over E: ChangeTracker.Clear() e nova tentativa (até 5×)
    E->>BE: SELECT ... P (saldo 0, xmin = 101)
    E->>E: produto.Debitar(1) sobre saldo 0
    Note over E: SaldoInsuficienteException → 422

    E-->>N1: 200 — saldo 1 → 0
    E-->>N2: 422 { disponivel: 0, solicitado: 1 }
```

O perdedor não recebe erro de concorrência — ele **relê e reavalia**. Se ainda
houvesse saldo, a segunda nota passaria normalmente. É o teste
`Dez_requisicoes_paralelas_sobre_saldo_5_devem_debitar_exatamente_5`: dez
requisições, cinco `200`, cinco `422`, saldo final exatamente `0`.

### 4.5 O rastro de observabilidade

```
Navegador          gera X-Correlation-Id (crypto.randomUUID)
   ↓ interceptorDeCorrelationId
Gateway            repassa o header
   ↓
Faturamento        MiddlewareDeCorrelationId → TraceIdentifier → escopo do Serilog
   ↓ PropagadorDeCorrelationId (DelegatingHandler)
Estoque            mesmo middleware, mesmo escopo de log
   ↓
ProblemDetails     correlationId no corpo do erro, visível ao usuário
```

Uma linha de `docker compose logs | grep <id>` mostra a operação inteira,
atravessando os dois serviços.

---

## 5. Modelo de dados

### Banco do Estoque

```
produtos                              movimentacoes_estoque
─────────────────────────────         ───────────────────────────────────
id             uuid  PK               id               uuid  PK
codigo         varchar(50) UNIQUE     produto_id       uuid
descricao      varchar(200)          quantidade       int
saldo          int                   tipo             int (1=Débito 2=Crédito)
                                     idempotency_key  varchar(100)
CHECK (saldo >= 0)                   nota_fiscal_id   uuid
xmin (coluna de sistema)             criado_em        timestamptz
  → row version do EF Core
                                     UNIQUE (idempotency_key, produto_id)
```

### Banco do Faturamento

```
notas_fiscais                    itens_nota                      comandos_impressao
──────────────────────────       ────────────────────────        ──────────────────────────
id           uuid  PK            id                uuid PK       idempotency_key varchar PK
numero       int   UNIQUE        nota_fiscal_id    uuid FK       nota_fiscal_id  uuid
status       int                 produto_id        uuid          status          int
criado_em    timestamptz         produto_codigo    varchar(50)   resposta_json   jsonb
impressa_em  timestamptz NULL    produto_descricao varchar(200)  criado_em       timestamptz
                                 quantidade        int           finalizado_em   timestamptz
SEQUENCE seq_numero_nota
                                 UNIQUE (nota_fiscal_id, produto_id)
```

`produto_codigo` e `produto_descricao` são intencionalmente redundantes: são o
snapshot fiscal, não uma cópia de cache.

**Não há chave estrangeira entre os bancos.** `produto_id` no Faturamento é uma
referência lógica, não física — é o preço, e a definição, de bancos por serviço.

---

## 6. Respostas ao questionário do desafio

As oito perguntas do enunciado, na ordem exata em que foram feitas.

---

### 6.1 Quais ciclos de vida do Angular foram utilizados

Quatro hooks, cada um escolhido pelo momento exato em que a informação de que o
componente precisa passa a existir.

| Hook | Onde | Por que ali, e não em outro lugar |
|---|---|---|
| **`ngOnInit`** | `PaginaDeProdutos`, `PaginaDeNota`, `PaginaDeNotas` | Carga inicial e montagem do pipeline de busca. **Não no construtor**: o construtor deve apenas injetar dependências; efeito colateral ali dificulta o teste e quebra a expectativa de quem lê. Em `PaginaDeNota` é também onde os parâmetros de rota já estão disponíveis (`rota.snapshot.paramMap`). |
| **`ngAfterViewInit`** | `PaginaDeProdutos`, `PaginaDeNota` | Único momento em que os `@ViewChild` estão resolvidos. Em `PaginaDeProdutos`, ligar `MatSort` e `MatPaginator` ao `MatTableDataSource` no `ngOnInit` daria `undefined` — a view ainda não existe. Em `PaginaDeNota`, é onde o foco vai para o primeiro campo. |
| **`ngOnDestroy`** | `PaginaDeProdutos` | Encerra o `Subject` da busca (`termoDeBusca.complete()`). Um `Subject` de longa vida que nunca completa é um vazamento silencioso. |
| **`ngOnChanges`** | `LinhaDeItem` | O componente é de apresentação puro e precisa **recalcular** a projeção de saldo sempre que `produto` ou `quantidade` mudam — e ambos chegam por `@Input`. `ngOnChanges` é o hook que reage a isso, com `SimpleChanges` permitindo verificar exatamente qual entrada mudou. |

**O que quase não foi preciso, e por quê.** No Angular moderno os hooks são
usados bem menos. Três recursos absorveram boa parte do trabalho que antes
exigia `ngOnInit`/`ngOnDestroy`:

- **`signal()` e `computed()`** substituem estado + recálculo manual. O
  `ServicoDeCarregamento` é um `signal` contador com um `computed` derivado —
  não há hook nenhum envolvido, e o template reage sozinho.
- **`takeUntilDestroyed(destroyRef)`** substitui o par
  `ngOnDestroy` + `takeUntil(destroy$)`. Em `PaginaDeProdutos` ele encerra a
  inscrição da busca automaticamente.
- **Componentes standalone com `inject()`** eliminam construtores cheios, e com
  eles boa parte da tentação de pôr lógica ali.

Um detalhe de contexto de injeção que vale registrar: o `DestroyRef` é capturado
**no campo da classe**, não dentro do `ngOnInit`. `takeUntilDestroyed()` só
encontra o `DestroyRef` sozinho dentro do contexto de injeção, e `ngOnInit` não
é um.

```typescript
// campo — dentro do contexto de injeção
private readonly destruicao = inject(DestroyRef);

ngOnInit(): void {
  this.termoDeBusca.pipe(
    debounceTime(300),
    distinctUntilChanged(),
    switchMap((termo) => this.servico.listar(termo, 1, 100)),
    takeUntilDestroyed(this.destruicao),   // precisa da referência explícita
  ).subscribe(…);
}
```

A aplicação roda **zoneless** (sem `zone.js`), o que torna essa disciplina ainda
mais relevante: a detecção de mudanças é dirigida por signals e pelos eventos do
próprio framework, não por monkey-patching do event loop.

---

### 6.2 Se foi feito uso da biblioteca RxJS e, em caso afirmativo, como

**Sim.** RxJS é usado onde há **assincronia e eventos no tempo**; `signal` é
usado onde há **estado**. Essa é a linha que separa os dois na aplicação inteira.

| Operador | Onde | O que resolve |
|---|---|---|
| `debounceTime(300)` | busca de produtos | Não dispara uma requisição por tecla digitada |
| `distinctUntilChanged()` | busca de produtos | Ignora reemissões do mesmo termo — digitar uma letra e apagar não refaz a busca |
| **`switchMap`** | busca de produtos | **Cancela a requisição anterior.** É o operador certo aqui, e não `mergeMap`: com `mergeMap`, uma resposta lenta de `"par"` poderia chegar depois de `"parafuso"` e sobrescrever a lista com o resultado errado. Com `switchMap`, a inscrição anterior é descartada — resposta fora de ordem não existe |
| `map` | `ServicoDeProdutos.buscarPorTermo` | Extrai `itens` da resposta paginada, mantendo o serviço com uma API limpa |
| **`forkJoin`** | `PaginaDeNota.ngOnInit` | Catálogo (Estoque) e nota (Faturamento) carregam **em paralelo** e a tela renderiza uma vez só, em vez de piscar duas |
| `of(null)` | `PaginaDeNota.ngOnInit` | Braço do `forkJoin` para o caso "nota nova": mantém a mesma estrutura para os dois caminhos, sem duplicar código |
| **`catchError` + `throwError`** | `interceptorDeErro` | Ponto único de tradução de `HttpErrorResponse` em `ErroDaApi`. Nenhum componente da aplicação faz `catchError` |
| **`finalize`** | `interceptorDeCarregamento` | Decrementa o contador de requisições em voo. Precisa rodar em **sucesso e em erro** — com `tap`, a barra de progresso ficaria presa após qualquer falha |
| `takeUntilDestroyed` | `PaginaDeProdutos` | Encerra a inscrição quando o componente morre, sem `ngOnDestroy` manual |
| `Subject` | `PaginaDeProdutos.termoDeBusca` | Ponte entre um evento imperativo do DOM (`input`) e o pipeline reativo |
| `Observable` | todos os serviços HTTP | `HttpClient` devolve `Observable`; **cancelável** por natureza, o que é exatamente o que `switchMap` explora |

O pipeline de busca completo, que combina quatro operadores para resolver quatro
problemas distintos:

```typescript
this.termoDeBusca.pipe(
  debounceTime(300),          // rajada de teclas → uma emissão
  distinctUntilChanged(),     // termo repetido → nada
  switchMap((t) => this.servico.listar(t, 1, 100)),  // resposta fora de ordem → impossível
  takeUntilDestroyed(this.destruicao),               // vazamento → impossível
).subscribe({
  next: (pagina) => (this.fonte.data = pagina.itens),
  error: (erro: ErroDaApi) => this.notificacao.erro(erro),
});
```

**Onde RxJS foi deliberadamente evitado.** Estado simples usa `signal`:
`processando` no botão de impressão, `notas` na listagem, `carregado` nas
páginas, o contador do serviço de carregamento. Nenhum deles envolve tempo ou
cancelamento — envolver um `BehaviorSubject` ali seria cerimônia sem ganho.

**Resumo em uma frase:** *RxJS onde há assincronia e eventos no tempo; signals
onde há estado.*

---

### 6.3 Quais outras bibliotecas foram utilizadas e para qual finalidade

#### Backend

| Biblioteca | Versão | Finalidade | Por que esta |
|---|---|---|---|
| **Entity Framework Core** | 10.0.11 | ORM, migrations, change tracking | O mapeamento de agregados com coleções encapsuladas (`_itens` como campo privado) e o suporte nativo a token de concorrência são exatamente o que o domínio exige |
| **Npgsql.EntityFrameworkCore.PostgreSQL** | 10.0.3 | Provider PostgreSQL | Dá acesso a recursos que o projeto usa de fato: `xmin` como row version, `jsonb`, `EF.Functions.ILike` |
| **FluentValidation** | 12.1.1 | Validação de formato dos DTOs de entrada | Separa **formato** (é um inteiro positivo?) de **regra de negócio** (há saldo?), que fica no domínio. Regras compostas em C# testável, sem atributos espalhados |
| **Microsoft.Extensions.Http.Resilience** (Polly) | 10.9.0 | Retry, timeout e circuit breaker no cliente HTTP | Núcleo do requisito obrigatório 2. Integra com `IHttpClientFactory` como pipeline declarativo, permitindo dois perfis distintos (com e sem disjuntor) sem duplicar código |
| **Serilog.AspNetCore** | 10.0.0 | Log estruturado com escopos | `BeginScope` com o Correlation ID é o que faz o rastro atravessar os dois serviços |
| **QuestPDF** | 2026.8.0 | Geração do PDF da nota | API fluente em C# puro, licença Community, sem dependência de binário nativo (ao contrário de wrappers de wkhtmltopdf) |
| **YARP** | 2.3.0 | Reverse proxy do gateway | Configuração declarativa em `appsettings`; o gateway inteiro cabe em 30 linhas |
| **Swashbuckle.AspNetCore** | 10.2.3 | Swagger / OpenAPI | Documentação navegável de cada serviço, útil para demonstrar as APIs sem Postman |

#### Backend — testes

| Biblioteca | Versão | Finalidade |
|---|---|---|
| **xUnit** | 2.9.3 | Framework de teste |
| **FluentAssertions** | 7.2.0 | Asserções legíveis, com a mensagem de falha explicando o *porquê* (`.Should().Be(x, "porque …")`) |
| **Testcontainers.PostgreSql** | 4.14.0 | Sobe um PostgreSQL 16 **real** por classe de teste. Indispensável: `xmin`, CHECK e índice UNIQUE são comportamento do PostgreSQL, e um banco em memória provaria nada |
| **WireMock.Net** | 2.15.0 | Simula o serviço de Estoque sob controle do teste — permite fazê-lo cair, demorar ou recusar, que é o que prova o requisito obrigatório 2 |
| **Microsoft.AspNetCore.Mvc.Testing** | 10.0.11 | `WebApplicationFactory` — sobe a aplicação inteira em memória, testando o pipeline HTTP real, middleware incluído |

#### Frontend

| Biblioteca | Versão | Finalidade |
|---|---|---|
| **Angular Material** | 22.1.3 | Componentes visuais — ver [6.4](#64-para-componentes-visuais-quais-bibliotecas-foram-utilizadas) |
| **Angular CDK** | 22.1.3 | Base do Material: overlay dos diálogos, `MatSort`, acessibilidade e foco |
| **RxJS** | 7.8 | Assincronia — ver [6.2](#62-se-foi-feito-uso-da-biblioteca-rxjs-e-em-caso-afirmativo-como) |
| **Vitest + jsdom** | 4.0 / 28.0 | Runner de teste padrão do Angular 22 (substituiu Karma/Jasmine) |
| **TypeScript** | 6.0 | Tipagem — usada de verdade: `FormGroup<{…}>` e `FormArray<GrupoDeItem>` tipados ponta a ponta, com `noImplicitReturns`, `noImplicitOverride` e `noPropertyAccessFromIndexSignature` ligados |
| **Prettier** | 3.8 | Formatação consistente |

#### O que foi deliberadamente **não** usado

| Não usado | Por quê |
|---|---|
| Biblioteca de UUID (`uuid`, `nanoid`) | `crypto.randomUUID()` é nativo do navegador e `Guid.CreateVersion7()` do .NET 10. Dependência a menos |
| **MediatR / CQRS** | Over-engineering para 14 endpoints. Cada camada extra de indireção é uma camada a mais para explicar sem que o sistema faça nada a mais |
| **AutoMapper** | Os DTOs são `record`s pequenos; um construtor explícito é mais claro e não some dentro de convenção mágica |
| **NgRx / store global** | O estado desta aplicação é local a cada tela. `signal` resolve, e uma store global seria cerimônia sem contrapartida |
| **Biblioteca de HTTP no frontend (axios etc.)** | `HttpClient` do Angular já entrega interceptors, cancelamento e `Observable` |

---

### 6.4 Para componentes visuais, quais bibliotecas foram utilizadas

**Angular Material 22** (com o **Angular CDK** por baixo), biblioteca oficial do
time do Angular. Motivos da escolha: acessibilidade e navegação por teclado
prontas, integração nativa com Reactive Forms, e componentes que já resolvem
exatamente o que o enunciado pede — tabela ordenável, diálogo, spinner de
processamento.

| Componente | Onde | O que resolve |
|---|---|---|
| `mat-table` + `MatTableDataSource` | Produtos, Notas | Tabelas com colunas declaradas no template |
| `MatSort` | Produtos | Ordenação por coluna, ligada no `ngAfterViewInit` |
| `MatPaginator` | Produtos | Paginação no cliente, com rótulos traduzidos por `PaginadorEmPortugues` |
| **`mat-progress-spinner`** | `BotaoDeImpressao` | **O "indicador de processamento" que o enunciado pede** — spinner de 20px dentro do próprio botão, no lugar do ícone, enquanto a impressão acontece |
| `mat-progress-bar` | `App` (toolbar) | Barra global indeterminada, alimentada pelo contador de requisições em voo |
| `mat-dialog` | Cadastro/edição de produto | Formulário modal, com foco e `Esc` tratados pelo CDK |
| `mat-snack-bar` | `ServicoDeNotificacao` | Toda mensagem de sucesso e de erro da aplicação |
| `mat-button-toggle` | Lista de notas | Filtro Todas / Abertas / Fechadas |
| `mat-form-field` + `mat-input` + `mat-select` | Formulários | Campos com label flutuante e exibição de erro de validação |
| `mat-card` | Página da nota | Agrupamento visual do formulário |
| `mat-toolbar` + `mat-icon` | Layout | Barra superior e navegação |
| **`mat-tooltip`** | Botão de impressão, ações da tabela | Explica **por que** um botão está desabilitado (*"Esta nota já foi impressa."*) — um botão cinza sem explicação é uma resposta pior que um erro |
| `mat-button` (variantes) | Toda a aplicação | Hierarquia visual de ações |

O tema é o Material 3 padrão, personalizado apenas com SCSS pontual em cada
componente. Sem biblioteca de ícones adicional: o `mat-icon` usa a fonte
**Material Icons**, e a tipografia é a **Roboto** — ambas carregadas do Google
Fonts no `index.html`.

---

### 6.5 Como foi realizado o gerenciamento de dependências no Golang (se aplicável)

**Não aplicável — a implementação é em C#/.NET 10**, e o enunciado permite a
escolha entre Go e C#. A resposta equivalente, no ecossistema efetivamente
utilizado:

#### .NET — NuGet

| Mecanismo | Arquivo | Equivalente em Go |
|---|---|---|
| Declaração de dependência | `<PackageReference Include="…" Version="…" />` nos `.csproj` | `require` no `go.mod` |
| Configuração comum a toda a solução | `Directory.Build.props` — `TargetFramework`, `Nullable`, `TreatWarningsAsErrors` | — (não há equivalente direto; em Go seriam flags de build) |
| Resolução do grafo | `dotnet restore` (implícito em `build`/`run`/`test`) | `go mod download` / `go mod tidy` |
| Referência entre projetos internos | `<ProjectReference>` — `Korp.Estoque` → `Korp.Compartilhado` | pacotes internos do módulo |
| Agrupamento da solução | `Korp.sln` | espaço de trabalho do módulo |

Duas decisões de configuração merecem destaque:

```xml
<!-- Directory.Build.props — herdado por todos os projetos da solução -->
<TargetFramework>net10.0</TargetFramework>
<Nullable>enable</Nullable>
<ImplicitUsings>enable</ImplicitUsings>
<TreatWarningsAsErrors>true</TreatWarningsAsErrors>
```

- **`Nullable enable`** — nulidade faz parte da assinatura dos tipos. O
  compilador reclama do que seria `NullReferenceException` em runtime.
- **`TreatWarningsAsErrors`** — **nenhum warning entra na `main`**. A solução
  compila com zero warnings, e uma nova dependência que introduza um os quebra
  o build imediatamente, em vez de acumular ruído.

**Versões são fixadas explicitamente**, sem intervalos flutuantes: o build é
reproduzível.

#### Frontend — npm

| Mecanismo | Arquivo |
|---|---|
| Declaração | `dependencies` / `devDependencies` no `package.json` |
| Travamento exato do grafo | `package-lock.json`, **versionado** |
| Instalação reproduzível | `npm ci` no `Dockerfile` (não `npm install` — `ci` respeita o lockfile estritamente) |
| Gerenciador fixado | `"packageManager": "npm@11.17.0"` |

#### Reprodutibilidade no build de container

Os `Dockerfile`s usam build multi-estágio e copiam **primeiro** os manifestos,
**depois** o código:

```dockerfile
COPY Directory.Build.props ./
COPY src/Korp.Compartilhado/*.csproj src/Korp.Compartilhado/
COPY src/Korp.Estoque/*.csproj src/Korp.Estoque/
RUN dotnet restore src/Korp.Estoque    # ← camada cacheada

COPY src/ src/                          # ← só isto invalida o cache
RUN dotnet publish src/Korp.Estoque -c Release -o /publicado
```

Mudar código não refaz o restore. A imagem final é a `aspnet:10.0` (runtime),
não a `sdk` — o compilador não vai para produção.

---

### 6.6 Quais frameworks foram utilizados no Golang ou C#

#### Backend — C# / .NET 10

| Framework | Papel | Por que |
|---|---|---|
| **ASP.NET Core 10** com **Minimal APIs** | Hospedagem HTTP, DI, middleware, configuração | Ver abaixo |
| **Entity Framework Core 10** | ORM, migrations, unit of work | O `DbContext` é a unidade de trabalho: `SaveChangesAsync` fecha a transação lógica. Change tracking permite que a entidade se comporte como objeto de domínio, não como saco de dados |
| **YARP 2.3** | Reverse proxy do gateway | Roteamento declarativo por configuração |
| **xUnit** | Framework de teste | Padrão do ecossistema .NET; `IClassFixture`/`IAsyncLifetime` casam bem com o ciclo de vida dos Testcontainers |

**Por que Minimal APIs e não Controllers.** Três razões:

1. **O handler cabe na tela.** Rota, parâmetros, validação e resposta ficam
   visíveis juntos. Um Controller espalharia a mesma informação entre atributos,
   assinatura e corpo do método.
2. **Injeção por parâmetro é explícita.** As dependências de cada operação
   aparecem na assinatura dela, não num construtor compartilhado por todo o
   Controller.
3. **Menos cerimônia para explicar.** Em um sistema cujo valor está nos
   mecanismos de consistência distribuída, cada linha de infraestrutura de
   framework é ruído que compete com o que realmente importa.

O agrupamento por recurso mantém a organização:

```csharp
var grupo = app.MapGroup("/produtos").WithTags("Produtos");
grupo.MapGet("/", …);
grupo.MapPost("/", …);
```

**Padrões arquiteturais aplicados:** camadas com dependências apontando para
dentro (`Api → Application → Domain`), agregados com invariantes protegidas
(setters privados, coleções encapsuladas), unit of work via `DbContext`, e
Saga com compensação para a transação distribuída.

#### Frontend

**Angular 22**, na configuração mais atual do framework:

| Recurso | O que muda |
|---|---|
| **Standalone components** | Sem NgModules. Cada componente declara seus próprios `imports` |
| **Zoneless** | Sem `zone.js`. Detecção de mudanças dirigida por signals — menos overhead e sem monkey-patching do event loop |
| **Signals** (`signal`, `computed`) | Estado reativo granular |
| **`inject()`** | Injeção sem construtor |
| **Reactive Forms tipados** | `FormGroup<{ produtoId: FormControl<string> }>` — o compilador valida o acesso aos controles |
| **Lazy loading por rota** | `loadComponent: () => import(…)` em todas as rotas: cada tela vira um chunk próprio |

---

### 6.7 Como foram tratados os erros e exceções no backend

A pergunta mais importante do questionário, porque o requisito obrigatório 2 vive
inteiro aqui. A estratégia tem **cinco camadas**.

#### Camada 1 — Exceções de domínio tipadas

Toda decisão de negócio que impede uma operação é uma exceção que carrega, ela
mesma, o código e o status que o cliente deve receber:

```csharp
public abstract class ExcecaoDeDominio(string codigo, string mensagem) : Exception(mensagem)
{
    public string Codigo { get; } = codigo;   // string estável para o frontend
    public abstract int StatusHttp { get; }   // a exceção sabe o próprio status
}
```

Isso inverte a relação usual: em vez de o endpoint decidir qual status devolver,
**quem sabe o que aconteceu é quem define a resposta**. A regra fica junto do
conhecimento.

Exceções que carregam dados do conflito viram payload automaticamente:

```csharp
public sealed class SaldoInsuficienteException(
    Guid produtoId, string codigoProduto, int disponivel, int solicitado) : ExcecaoDeDominio(…)
{
    public int Disponivel { get; } = disponivel;
    public int Solicitado { get; } = solicitado;
    public override int StatusHttp => 422;
}
```

#### Camada 2 — Middleware único de tradução

Um `UseExceptionHandler` traduz exceção em `ProblemDetails` (RFC 7807):

```json
{
  "status": 422,
  "title": "Regra de negócio não atendida",
  "detail": "Saldo insuficiente para o produto PAR-M8: disponível 1, solicitado 2.",
  "instance": "/notas/{id}/imprimir",
  "codigo": "saldo_insuficiente",
  "correlationId": "3f2a…",
  "disponivel": 1,
  "solicitado": 2
}
```

`disponivel` e `solicitado` chegam ali por reflexão sobre as propriedades
declaradas na exceção — sem código de mapeamento por tipo.

**A consequência prática: não existe um único `try/catch` nos endpoints.**
Comparação direta:

```csharp
// O que NÃO existe neste código:
try { ... }
catch (SaldoInsuficienteException e) { return Results.UnprocessableEntity(new { ... }); }
catch (RecursoNaoEncontradoException e) { return Results.NotFound(...); }

// O que existe:
nota.IniciarImpressao();   // a entidade lança; o middleware responde
```

O nível de log também é decidido ali: `LogError` com stack trace para 5xx,
`LogWarning` conciso para erro de negócio. Regra de negócio recusada **não é
erro do sistema** e não deve poluir o log de erros.

#### Camada 3 — A distinção que organiza tudo: transitório × de negócio

| | Transitório | De negócio |
|---|---|---|
| **Exemplos** | timeout, 5xx, conexão recusada, circuito aberto | saldo insuficiente, nota já fechada, código duplicado |
| **Status** | 503, 504 | 400, 404, 409, 422 |
| **Polly retenta?** | **Sim** — 3× exponencial com jitter | **Não** — passa direto |
| **Frontend oferece "tentar de novo"?** | Sim (`ehRetentavel`) | Não |
| **Precisa de compensação?** | Sim (o débito pode ter ocorrido) | Depende: 422 no débito, não |

Essa distinção não é decorativa — ela atravessa quatro pontos independentes do
código, e sem ela cada um deles tomaria a decisão errada:

```csharp
// 1. Polly: o que vale a pena retentar
ShouldHandle = a => ValueTask.FromResult(
    a.Outcome.Exception is HttpRequestException or TimeoutException
    || a.Outcome.Result is { StatusCode: RequestTimeout or TooManyRequests
        or InternalServerError or BadGateway or ServiceUnavailable or GatewayTimeout });

// 2. ClienteDeEstoque: o que é falha de comunicação e não resposta do Estoque
private static bool EhFalhaDeComunicacao(Exception e) =>
    e is HttpRequestException or TaskCanceledException or TimeoutException
      or ExecutionRejectedException;

// 3. ServicoDeImpressao: o que precisa de estorno
if (causa is not SaldoInsuficienteNoEstoqueException)
    await estoque.CancelarReserva(idempotencyKey, ct);

// 4. Frontend: o que oferece nova tentativa ao usuário
get ehRetentavel(): boolean { return this.status === 503 || this.status === 504 || this.status === 0; }
```

O item 2 nasceu de um bug real: `ExecutionRejectedException` — a rejeição do
Polly quando o circuito está **aberto** ou o timeout por tentativa estoura —
não é `HttpRequestException`. Sem incluí-la, ela escapava do `catch` e virava
**500 genérico**, exatamente no cenário do requisito obrigatório 2. O usuário
recebia "erro interno" quando a resposta correta era "o estoque está fora,
tente de novo".

#### Camada 4 — Resiliência no cliente HTTP

Dois pipelines Polly registrados via `IHttpClientFactory` — ver a tabela na
[seção 3.3](#33-korpfaturamento--o-orquestrador). O ponto essencial é que a
**compensação não passa pelo circuit breaker**, porque ela existe justamente
para o momento em que o disjuntor acabou de abrir.

#### Camada 5 — Compensação e o estado que sobra

Quando a falha ocorre **depois** do débito, tratar o erro não basta — é preciso
desfazer. `ServicoDeImpressao.Compensar` devolve a nota para Aberta no banco
local e pede o estorno ao Estoque, nessa ordem.

E quando a própria compensação falha? Ela é **best-effort**, com log explícito:

```csharp
catch (Exception excecao) when (EhFalhaDeComunicacao(excecao))
{
    logger.LogError(excecao,
        "Não foi possível compensar a reserva {Chave}. Requer reconciliação manual.",
        idempotencyKey);
}
```

A decisão: **não derrubar a resposta ao usuário por causa de um estorno que
falhou.** O erro original é o que ele precisa ver. A inconsistência fica
registrada, com chave e correlation ID, para reconciliação — e um sistema em
produção teria aqui um job de varredura sobre `comandos_impressao` com status
`Falhou`.

#### A tabela completa exceção → resposta

| Exceção | Status | `codigo` | Retentável | Onde nasce |
|---|---|---|---|---|
| `ValidacaoDeDominioException` | 400 | `validacao_dominio` | Não | FluentValidation, invariantes de entidade |
| `ValidacaoDeDominioExceptionComCodigo` | 400 | próprio (ex.: `idempotency_key_ausente`) | Não | Header obrigatório ausente |
| `RecursoNaoEncontradoException` | 404 | `recurso_nao_encontrado` | Não | Busca por ID inexistente |
| `ConflitoDeEstadoException` | 409 | próprio (`nota_nao_esta_aberta`, `codigo_duplicado`, `impressao_em_andamento`, `nota_sem_itens`…) | Não | Máquina de estados, unicidade |
| `SaldoInsuficienteException` | 422 | `saldo_insuficiente` | **Não** | `Produto.Debitar` |
| `SaldoInsuficienteNoEstoqueException` | 422 | `saldo_insuficiente` | **Não** | Tradução do 422 do Estoque |
| `EstoqueIndisponivelException` | 503 | `estoque_indisponivel` | **Sim** | Falha de comunicação após todas as retentativas |
| qualquer outra | 500 | `erro_interno` | — | Bug — logado com stack trace, detalhes **não** expostos ao cliente |

**400 vs. 422** é uma distinção deliberada: 400 é *"sua requisição está
malformada"*; 422 é *"sua requisição está perfeita, mas o estado do sistema não
permite atendê-la"*. Saldo insuficiente é o segundo caso, e essa diferença é o
que permite ao frontend saber que retentar é inútil.

#### Rastreabilidade

Todo `ProblemDetails` carrega o `correlationId`, que é o mesmo identificador
gerado pelo navegador e propagado até o Estoque. Um erro reportado pelo usuário
é rastreável com um único `grep` nos logs dos dois serviços.

---

### 6.8 Caso a implementação utilize C#, indicar se foi utilizado LINQ e de que forma

**Sim, extensivamente** — e em duas modalidades distintas, com escolha
deliberada entre elas.

#### A distinção que organiza o uso

| | LINQ to Entities | LINQ to Objects |
|---|---|---|
| Opera sobre | `IQueryable<T>` | `IEnumerable<T>` |
| Executa em | **PostgreSQL** (traduzido para SQL) | **Memória** do processo |
| Usado para | Filtro, projeção, junção, paginação, agregação sobre dados **no banco** | Regras de domínio sobre coleções **já carregadas** |
| Risco de confundir | Um `.ToList()` cedo demais materializa a tabela inteira e transforma o filtro seguinte em varredura em memória | — |

Manter essa fronteira consciente é o que impede o clássico
"consulta de duas linhas que puxa 200 mil registros".

#### 1. Composição condicional de `IQueryable` — o filtro que só existe se for usado

```csharp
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
```

**Por quê:** a árvore de expressão é montada em memória e só vira SQL no
`await`. Sem termo de busca, o `WHERE` simplesmente não existe na consulta.
`ILike` é o `ILIKE` do PostgreSQL — busca sem diferenciar maiúsculas, sem
`LOWER()` dos dois lados. E o `Skip`/`Take` vira `OFFSET`/`LIMIT`: a paginação
acontece no banco, não depois de trazer tudo.

#### 2. Projeção antes da materialização

```csharp
public static IQueryable<ProdutoResposta> ProjetarParaResposta(this IQueryable<Produto> consulta) =>
    consulta.Select(p => new ProdutoResposta(p.Id, p.Codigo, p.Descricao, p.Saldo));
```

**Por quê:** o `Select` dentro do `IQueryable` faz o SQL trazer **apenas as
colunas necessárias**, sem materializar a entidade nem ativar change tracking.
Combinado com `AsNoTracking()`, uma listagem não paga nada de rastreamento.
Sendo um método de extensão sobre `IQueryable`, a projeção é reutilizada em
listagem e busca por ID sem duplicar a lista de campos.

#### 3. `join` para reconstruir a resposta idempotente

```csharp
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
```

**Por quê:** é o caminho rápido da idempotência. Quando uma reserva chega com
chave já usada, o serviço precisa devolver a resposta original — que não está
armazenada, mas é **reconstituível** a partir do ledger de movimentações. Uma
única consulta, com `JOIN` no banco, e **nenhum efeito colateral repetido**.
Sintaxe de query em vez de método aqui porque o `join` fica mais legível assim.

#### 4. Consulta parametrizada com `Contains` → `IN`

```csharp
var ids = requisicao.Itens.Select(i => i.ProdutoId).ToList();   // LINQ to Objects
var produtos = await contexto.Produtos
    .Where(p => ids.Contains(p.Id))                             // LINQ to Entities → IN (...)
    .ToDictionaryAsync(p => p.Id, ct);
```

**Por quê:** carrega todos os produtos da reserva em **uma** consulta, e o
`ToDictionaryAsync` já entrega a estrutura de acesso por ID que o laço de débito
usa em seguida. A alternativa — um `SELECT` por item dentro do laço — seria N+1
dentro de uma transação aberta, que é onde N+1 dói mais.

#### 5. LINQ to Objects nas regras de domínio

```csharp
// NotaFiscal — a coleção já está carregada; isto é regra, não consulta
var existente = _itens.SingleOrDefault(i => i.ProdutoId == produtoId);
if (existente is not null) { existente.SomarQuantidade(quantidade); return; }

// Validador — produto repetido na mesma nota
RuleFor(x => x.Itens)
    .Must(itens => itens.Select(i => i.ProdutoId).Distinct().Count() == itens.Count);

// PDF — total de itens do documento
texto.Span($"Total de itens: {nota.Itens.Sum(i => i.Quantidade)}");

// Middleware de erro — propriedades da exceção que viram campos do ProblemDetails
dominio.GetType().GetProperties()
    .Where(p => p.DeclaringType == dominio.GetType()
                && !typeof(Exception).IsAssignableFrom(p.PropertyType))
```

**Por quê:** aqui os dados **já estão em memória** — são o agregado carregado ou
o DTO recebido. `SingleOrDefault`, `Distinct`, `Sum` e `Where` expressam a regra
de negócio de forma direta, e nenhum deles toca o banco.

#### 6. LINQ sobre metadados, na configuração do EF

```csharp
foreach (var propriedade in modelBuilder.Model.GetEntityTypes()
             .SelectMany(e => e.GetProperties()))
{
    propriedade.SetColumnName(ParaSnakeCase(propriedade.Name));
}
```

**Por quê:** `SelectMany` achata entidades × propriedades em uma sequência única,
aplicando a convenção `snake_case` do PostgreSQL ao modelo inteiro em três
linhas — em vez de anotar cada coluna à mão.

#### No frontend, o equivalente

TypeScript não tem LINQ, mas a mesma disciplina de transformação declarativa
aparece nos métodos de array e nos operadores RxJS:

```typescript
// map/reduce/some — o LINQ to Objects do TypeScript
totalDeItens = (nota: Nota) => nota.itens.reduce((s, i) => s + i.quantidade, 0);
produtoJaUsado = (id: string, atual: number) =>
    this.itens.controls.some((c, i) => i !== atual && c.controls.produtoId.value === id);

// map no pipeline RxJS — projeção sobre o fluxo assíncrono
switchMap((termo) => this.listar(termo, 1, 20)),
map((pagina) => pagina.itens),
```

---

## 7. Estratégia de testes

**87 testes**: 71 no backend (37 Estoque + 34 Faturamento) e 16 no frontend.

| Nível | Pasta | Qtd. | Ferramentas | O que prova |
|---|---|---|---|---|
| **Domínio** | `*/Dominio/` | 25 | xUnit, FluentAssertions | Invariantes puras, sem banco nem HTTP: `Produto.Debitar`/`Creditar`, a máquina de estados de `NotaFiscal`, o mapeamento das exceções para status |
| **Persistência** | `Estoque.Testes/Integracao/` | 4 | Testcontainers (PostgreSQL 16 real) | Que as garantias **do banco** existem de verdade: CHECK de saldo, UNIQUE de código, UNIQUE de idempotência |
| **API do Estoque** | `Estoque.Testes/Api/` | 19 | `WebApplicationFactory` + Testcontainers | Pipeline HTTP completo, middleware incluído: CRUD, reservas, compensação, concorrência, `ProblemDetails` |
| **API do Faturamento** | `Faturamento.Testes/Integracao/` | 23 | `WebApplicationFactory` + Testcontainers + WireMock | Impressão, falhas do Estoque sob controle, numeração sequencial, PDF |
| **Frontend** | `frontend/src/app/` | 16 | Vitest + jsdom, `HttpTestingController` | Interceptor de erro, serviço de produtos, e a política da chave de idempotência do botão |

**Nada de banco em memória.** `xmin`, CHECK constraint, índice UNIQUE e SEQUENCE
são comportamento do PostgreSQL. Testá-los contra um fake provaria que o fake
funciona.

**WireMock para provar a falha.** É o que permite fazer o Estoque cair, demorar
ou recusar sob controle do teste — sem isso, o requisito obrigatório 2 seria
testável apenas à mão.

Os testes que valem citar por nome, porque são os requisitos do enunciado
transformados em prova executável:

| Teste | Requisito |
|---|---|
| `Estoque_fora_do_ar_deve_responder_503_e_manter_a_nota_aberta` | Obrigatório 2 |
| `Apos_o_estoque_voltar_a_mesma_nota_deve_imprimir_normalmente` | Obrigatório 2 — a **recuperação** |
| `Falha_apos_o_debito_deve_disparar_a_compensacao` | Obrigatório 2 — o caso difícil |
| `Timeout_do_estoque_deve_ser_tratado_como_indisponibilidade` | Obrigatório 2 |
| `Nao_deve_retentar_erro_de_negocio` | Obrigatório 2 — retentativa **seletiva** |
| `Duas_notas_disputando_saldo_1_apenas_uma_pode_vencer` | Opcional (a) |
| `Dez_requisicoes_paralelas_sobre_saldo_5_devem_debitar_exatamente_5` | Opcional (a) |
| `Duplo_clique_simultaneo_deve_debitar_uma_unica_vez` | Opcional (c) |
| `Mesma_chave_duas_vezes_deve_devolver_a_resposta_original` | Opcional (c) |
| `Cancelar_duas_vezes_deve_devolver_o_saldo_uma_unica_vez` | Opcional (c) — compensação idempotente |
| `Cem_leituras_paralelas_nao_podem_repetir_numero` | Numeração sequencial |
| `Saldo_negativo_deve_ser_recusado_pelo_CHECK_do_banco` | Banco real |

---

## 8. Decisões, desvios e o que ficou de fora

### Decisões que valeram a pena

| Decisão | Alternativa descartada | Por quê |
|---|---|---|
| Bancos separados por serviço | Esquemas no mesmo PostgreSQL | Sem isso o problema distribuído desaparece, e com ele os requisitos 2 e (c) |
| Idempotência garantida por índice UNIQUE | Verificação na aplicação | Um `if` não sobrevive a duas requisições concorrentes |
| Concorrência otimista com `xmin` | `SELECT ... FOR UPDATE` | Sem coluna extra, sem lock segurado durante uma chamada de rede |
| Retentativa seletiva | Retentar tudo | Retentar 422 só faz o usuário esperar mais pelo mesmo "não" |
| Compensação sem circuit breaker | Reusar o cliente padrão | O disjuntor acabou de abrir por causa da falha que estamos compensando |
| Snapshot do produto no item da nota | Consultar o Estoque ao exibir | Documento fiscal é imutável; e uma chamada de rede a menos por leitura |
| Minimal APIs | Controllers | O handler cabe na tela — é código explicável |
| Sem MediatR/CQRS | CQRS completo | Over-engineering para 14 endpoints |

### Bugs reais encontrados e corrigidos

Cinco, todos achados durante o desenvolvimento. Valem registro porque nenhum
deles era óbvio no papel:

1. **Rejeições do Polly viravam 500.** `ExecutionRejectedException` (circuito
   aberto, timeout por tentativa) não é `HttpRequestException` e escapava do
   `catch`. O usuário recebia "erro interno" no cenário exato do requisito
   obrigatório 2.
2. **O handler de erro derrubava a si mesmo.** `EstoqueIndisponivelException`
   guarda a exceção interna; a serialização do `ProblemDetails` tentava
   serializá-la e falhava — a requisição morria sem resposta.
3. **A compensação nunca saía.** O estorno passava pelo circuit breaker que
   acabara de abrir. Hoje usa pipeline próprio, sem disjuntor.
4. **Item novo em nota rastreada virava `UPDATE`.** O EF assume PK gerada pelo
   banco para `Guid`; sem `ValueGeneratedNever()`, um item adicionado a uma nota
   já carregada gerava `UPDATE` de linha inexistente.
5. **O botão de impressão travava após um erro.** O frontend reenviava a mesma
   chave de idempotência em toda retentativa, mas o Faturamento já havia
   compensado e encerrado aquela tentativa — a mesma chave voltava
   `409 impressao_falhou_anteriormente` até recarregar a página. **Nenhum teste
   pegou este**; só apareceu clicando no botão com o container do Estoque
   derrubado.

O quinto é o mais instrutivo: a suíte inteira estava verde, e o comportamento
estava errado. Foi corrigido preservando a chave **apenas** quando `status === 0`
— o único caso em que o débito é genuinamente incerto.

### O que ficou de fora, e por quê

| Item | Motivo |
|---|---|
| **Requisito opcional (b) — IA** | Escolha deliberada de prazo. Havia tempo para uma funcionalidade de IA **ou** para o polimento dos mecanismos de consistência distribuída; a segunda é o que os requisitos **obrigatórios** pedem. Um recurso vistoso não compensaria uma compensação frágil |
| **Autenticação e autorização** | Fora do escopo do enunciado. O gateway é o ponto natural para adicioná-las |
| **Mensageria / outbox** | O enunciado exige resposta síncrona enquanto o spinner gira. Uma fila daria melhor desacoplamento ao custo de não poder responder "fechada" na mesma requisição |
| **Job de reconciliação** | A inconsistência residual (estorno que falhou) é **detectável** — `comandos_impressao` com status `Falhou` e log com a chave. O varredor automático seria o próximo passo em produção |
| **Cancelamento/estorno de nota fechada** | Não pedido pelo enunciado. A infraestrutura existe (`Creditar`, `Cancelar` idempotente) |
| **Cache de catálogo no Faturamento** | Otimização prematura no volume deste exercício, e traria invalidação como problema novo |

### Se houvesse mais tempo

1. **Job de reconciliação** varrendo comandos `Falhou` e conferindo se o estorno
   correspondente existe no Estoque.
2. **Testes de contrato** (Pact) entre Faturamento e Estoque, para que uma
   mudança de contrato quebre o build e não a produção.
3. **OpenTelemetry** — o Correlation ID já dá o rastro; tracing distribuído daria
   também a latência de cada salto.
4. **Requisito opcional (b)** — interpretação de linguagem natural para
   pré-preencher os itens da nota, com o modelo apenas **sugerindo** e o usuário
   confirmando, passando pelas mesmas validações de domínio.

---

**Arthur Roberto de Paula Neto** — teste prático Korp, agosto de 2026
