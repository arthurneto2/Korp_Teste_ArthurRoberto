# Sistema de Emissão de Notas Fiscais

Sistema distribuído para cadastro de produtos, emissão de notas fiscais e
impressão com baixa de estoque, construído como teste prático para a **Korp**.

Dois microsserviços em **.NET 10**, cada um com seu próprio banco **PostgreSQL**,
atrás de um **gateway YARP**, com interface em **Angular 22**. Tudo sobe com um
único `docker compose up`.

---

## O problema

O enunciado descreve um fluxo aparentemente simples:

> Ao clicar em Imprimir, exibir um indicador de processamento, mudar o status da
> nota para Fechada e **atualizar o saldo dos produtos** conforme a quantidade
> utilizada. Saldo anterior 10, nota usa 2 → novo saldo 8.

O detalhe que muda tudo é o requisito obrigatório 1: **produtos e notas vivem em
microsserviços diferentes**. Isso significa que a nota fechar e o saldo baixar
são escritas em **dois bancos de dados diferentes**, e não existe transação ACID
entre eles.

Daí nascem quatro perguntas que o sistema precisa responder, e que são o
verdadeiro problema deste projeto:

| Pergunta | O que acontece se ignorada |
|---|---|
| E se o Estoque cair depois de debitar, mas antes da nota fechar? | Saldo baixado, nota aberta — estoque some sem documento fiscal |
| E se o usuário clicar duas vezes no botão Imprimir? | Saldo debitado duas vezes pela mesma nota |
| E se duas notas disputarem o mesmo saldo 1 ao mesmo tempo? | Saldo negativo, ou uma das notas fecha sem lastro |
| E se o Estoque estiver simplesmente fora do ar? | Erro genérico 500, usuário sem saber se pode tentar de novo |

## A solução, em uma frase

**Não há transação distribuída — há um comando idempotente, retentativa apenas
do que é transitório, e compensação explícita quando o débito já ocorreu mas o
fechamento não pôde ser concluído.**

Concretamente:

- **Idempotência com garantia do banco.** Cada tentativa de impressão carrega um
  `Idempotency-Key`. No Faturamento ele é a **chave primária** da tabela
  `comandos_impressao`; no Estoque, um **índice UNIQUE** sobre
  `(idempotency_key, produto_id)`. Repetir a chave não repete o efeito — quem
  arbitra é o PostgreSQL, não um `if` na aplicação.
- **Concorrência otimista via `xmin`.** A coluna de sistema do PostgreSQL vira
  token de concorrência do EF Core. Duas transações disputando o mesmo produto:
  a perdedora recebe `DbUpdateConcurrencyException`, relê o saldo e tenta de
  novo (até 5 vezes). Nenhum bloqueio pessimista, nenhuma coluna extra.
- **Retentativa seletiva.** O cliente HTTP (Polly, via
  `Microsoft.Extensions.Http.Resilience`) retenta timeout, 5xx e falha de rede —
  e **nunca** 422 ou 409. Retentar um erro de negócio só faz o usuário esperar
  mais para receber o mesmo "não".
- **Compensação explícita.** Se a impressão falha depois do débito, a nota volta
  para Aberta e o Faturamento chama `DELETE /reservas/{chave}` no Estoque, que
  credita de volta. Essa chamada usa um pipeline HTTP **sem circuit breaker** —
  o disjuntor teria acabado de abrir exatamente por causa da falha que estamos
  compensando.
- **Erros que dizem o que fazer.** Toda exceção de domínio vira um
  `ProblemDetails` (RFC 7807) com `codigo`, `status` e `correlationId`. O
  frontend distingue "tente de novo" (503) de "não adianta" (422) e mostra a
  mensagem certa.

O detalhamento completo, com o diagrama de cada mecanismo e as respostas ao
questionário do desafio, está em **[DETALHAMENTO_TECNICO.md](DETALHAMENTO_TECNICO.md)**.

---

## Arquitetura

```
                        ┌──────────────────────────┐
                        │  Angular 22 (nginx :4200)│
                        │  produtos · notas · PDF  │
                        └────────────┬─────────────┘
                                     │ /api/**  (mesma origem, sem CORS)
                        ┌────────────▼─────────────┐
                        │   Gateway YARP  :8080    │
                        │  /api/estoque/**         │
                        │  /api/faturamento/**     │
                        └──────┬─────────────┬─────┘
                               │             │
              ┌────────────────▼───┐   ┌─────▼──────────────────┐
              │  Korp.Estoque      │   │  Korp.Faturamento      │
              │  :5001             │◄──┤  :5002                 │
              │  produtos          │HTTP│  notas · impressão·PDF│
              │  movimentações     │   │  comandos_impressao    │
              └────────┬───────────┘   └───────────┬────────────┘
                       │                           │
              ┌────────▼───────────┐   ┌───────────▼────────────┐
              │ PostgreSQL :5433   │   │  PostgreSQL :5434      │
              │ (banco do Estoque) │   │  (banco do Faturamento)│
              └────────────────────┘   └────────────────────────┘
```

**Dois bancos, e não dois esquemas no mesmo banco.** É o que torna o problema
real: se compartilhassem uma conexão, uma transação resolveria tudo e os
requisitos de falha e idempotência virariam decoração.

**A comunicação é síncrona (HTTP).** Uma fila daria melhor desacoplamento, mas o
enunciado exige que o usuário veja o resultado da impressão **enquanto o spinner
gira** — o que pede resposta imediata, não eventual.

---

## Como executar

**Pré-requisitos:** apenas Docker e Docker Compose. Nada de .NET SDK ou Node
instalados na máquina — tudo compila dentro dos containers.

```bash
cp .env.example .env      # ajuste as senhas se quiser
docker compose up -d --build
```

A primeira execução leva alguns minutos (compila backend e frontend). As
migrations do EF Core são aplicadas automaticamente no startup de cada serviço.

| Serviço | Endereço |
|---|---|
| **Interface** | http://localhost:4200 |
| Gateway | http://localhost:8080 |
| Swagger do Estoque | http://localhost:5001/swagger |
| Swagger do Faturamento | http://localhost:5002/swagger |
| PostgreSQL do Estoque | `localhost:5433` |
| PostgreSQL do Faturamento | `localhost:5434` |

Verificar se subiu:

```bash
docker compose ps          # 6 containers, todos healthy
curl http://localhost:8080/health
```

Para derrubar tudo, inclusive os dados:

```bash
docker compose down -v
```

### Desenvolvimento sem Docker

```bash
# backend (dois terminais)
dotnet run --project src/Korp.Estoque
dotnet run --project src/Korp.Faturamento

# frontend — usa proxy.conf.json para falar com o gateway em :8080
cd frontend && npm install && npm start
```

### Rodar os testes

```bash
dotnet test                                  # 71 testes (37 Estoque + 34 Faturamento)
cd frontend && npx ng test --watch=false     # 16 testes (frontend)
```

Os testes de backend usam **Testcontainers**: sobem um PostgreSQL 16 real por
classe de teste. Docker precisa estar rodando. Nada de banco em memória — `xmin`,
CHECK constraint e índice UNIQUE são comportamento do PostgreSQL, e testá-los
contra um fake não provaria nada.

---

## Funcionalidades

| Tela | O que faz |
|---|---|
| **Produtos** | Cadastro, edição e exclusão. Tabela com busca reativa (`debounceTime` + `switchMap`), ordenação e paginação. Código e saldo são imutáveis após a criação — o saldo só muda por movimentação. |
| **Notas fiscais** | Lista com filtro por status (Todas / Abertas / Fechadas), botão de impressão em cada linha e link para o PDF das notas fechadas. |
| **Nota (novo/editar)** | Formulário com `FormArray`: itens entram e saem dinamicamente. Cada linha projeta o saldo resultante e avisa em vermelho se ficaria negativo, antes mesmo de enviar. Nota fechada abre em modo somente leitura. |
| **Impressão** | Botão com spinner embutido. Ao concluir: status vira Fechada, saldos baixam, mensagem de confirmação. Nota já fechada tem o botão desabilitado com tooltip explicando o motivo. |
| **PDF** | Documento A4 gerado com QuestPDF, servido `inline` — abre em aba nova, não força download. |

---

## Requisitos do enunciado

### Funcionalidades

| Requisito | Onde está | Teste que comprova |
|---|---|---|
| Cadastro de produtos (código, descrição, saldo) | `EndpointsDeProduto`, `Produto` | `ProdutoEndpointTestes`, `ProdutoTestes` |
| Nota com numeração sequencial e status Aberta | `NotaFiscal`, `FaturamentoDbContext.ProximoNumeroDeNota` | `NumeracaoTestes`, `NotaEndpointTestes` |
| Múltiplos produtos com quantidades | `ItemDeNota`, `FormArray` na `PaginaDeNota` | `NotaFiscalTestes` |
| Botão de impressão com indicador de processamento | `BotaoDeImpressao` + `mat-progress-spinner` | `botao-de-impressao.spec.ts` |
| Status vira Fechada após imprimir | `NotaFiscal.ConcluirImpressao` | `ImpressaoTestes` |
| Não permitir imprimir nota que não esteja Aberta | `NotaFiscal.ExigirAberta` (409) | `Nota_ja_fechada_nao_pode_ser_impressa_novamente` |
| Saldo baixa conforme a quantidade (10 − 2 = 8) | `Produto.Debitar` via `ServicoDeReserva` | `Deve_debitar_o_saldo_e_devolver_o_resultado` |

### Obrigatórios

| Requisito | Onde está | Teste que comprova |
|---|---|---|
| **1. Microsserviços** | `src/Korp.Estoque` e `src/Korp.Faturamento`, bancos separados | — |
| **2. Tratamento de falhas** | `ClienteDeEstoque` (Polly), `ServicoDeImpressao.Compensar` | `FalhaTestes` — 5 cenários, incluindo queda e recuperação |
| **3. Banco de dados real** | Dois PostgreSQL 16 em containers isolados | `PersistenciaTestes` (Testcontainers) |

### Opcionais

| Requisito | Status | Onde está | Teste que comprova |
|---|---|---|---|
| **(a) Concorrência** | ✅ Implementado | `ProdutoConfiguracao` (`xmin` como row version) + retentativa em `ServicoDeReserva` | `ConcorrenciaTestes` — saldo 1 disputado por 2 notas; 10 requisições paralelas sobre saldo 5 |
| **(b) Inteligência artificial** | ❌ Não implementado | — | — |
| **(c) Idempotência** | ✅ Implementado | `comandos_impressao` (PK) + `ix_movimentacoes_idempotency_key` (UNIQUE) | `ImpressaoTestes` — duplo clique simultâneo debita uma única vez |

O requisito opcional (b) foi deliberadamente deixado de fora. Havia tempo para
uma das duas coisas — uma funcionalidade de IA ou o polimento dos mecanismos de
consistência distribuída — e a segunda é o que os requisitos **obrigatórios**
pedem. Um recurso de IA aparente não compensaria uma compensação frágil.

---

## Roteiro de demonstração

Reproduz o exemplo do enunciado e os cenários de falha:

```bash
# 1. Sistema no ar
docker compose up -d --build
```

1. Abra http://localhost:4200 → **Produtos** → *Novo produto*
   `PAR-M8` / `Parafuso sextavado M8` / saldo `10`
2. **Notas fiscais** → *Nova nota* → produto `PAR-M8`, quantidade `2` → *Salvar*
   A nota nasce **Aberta** com número sequencial.
3. Clique em **Imprimir** → spinner → status **Fechada**
4. Volte em **Produtos**: o saldo agora é **8**. ✅
5. Tente imprimir de novo: o botão está desabilitado, com tooltip
   *"Esta nota já foi impressa."*
6. Clique no ícone de PDF: o documento abre em aba nova.

**Falha e recuperação (requisito obrigatório 2):**

```bash
docker compose stop estoque-service
```

7. Crie outra nota e clique em **Imprimir** → mensagem clara
   *"O serviço de estoque está indisponível no momento."*, e **a nota continua
   Aberta** — nada de status inconsistente.

```bash
docker compose start estoque-service
```

8. Clique em **Imprimir** de novo → funciona normalmente. Nenhum saldo foi
   perdido nem debitado em dobro no meio do caminho.

**Concorrência e idempotência (opcionais a e c):**

```bash
dotnet test --filter ConcorrenciaTestes   # saldo 1 disputado por 2 notas
dotnet test --filter ImpressaoTestes      # duplo clique debita uma vez só
```

**Correlation ID atravessando os serviços:**

```bash
docker compose logs faturamento-service estoque-service | grep <correlation-id>
```

O mesmo identificador aparece nos logs dos dois serviços, gerado pelo navegador
e propagado por um interceptor no Angular e por um `DelegatingHandler` no
Faturamento.

---

## Estrutura do repositório

```
├── src/
│   ├── Korp.Compartilhado/     middleware de erro (RFC 7807), correlation ID,
│   │                           hierarquia de exceções de domínio
│   ├── Korp.Estoque/           produtos, saldos, reservas idempotentes
│   ├── Korp.Faturamento/       notas, impressão, compensação, PDF
│   └── Korp.Gateway/           YARP: /api/estoque/** e /api/faturamento/**
├── tests/
│   ├── Korp.Estoque.Testes/    domínio, endpoints, concorrência, persistência
│   └── Korp.Faturamento.Testes/ domínio, impressão, falhas, numeração, PDF
├── frontend/
│   └── src/app/
│       ├── nucleo/             interceptors, tradução de erro, modelos
│       ├── produtos/           tela e serviço de produtos
│       └── notas/              tela de notas, formulário, botão de impressão
├── docker-compose.yml          6 containers: 2 bancos, 2 serviços, gateway, front
├── DETALHAMENTO_TECNICO.md     documento técnico e respostas ao questionário
└── README.md
```

## Variáveis de ambiente

Copie `.env.example` para `.env`. Todas têm padrão de desenvolvimento no
`docker-compose.yml`, então o sistema sobe mesmo sem o arquivo.

| Variável | Padrão | Para quê |
|---|---|---|
| `POSTGRES_ESTOQUE_DB` | `estoque` | Banco do serviço de Estoque |
| `POSTGRES_ESTOQUE_USER` | `korp` | Usuário do banco do Estoque |
| `POSTGRES_ESTOQUE_PASSWORD` | `korp` | Senha do banco do Estoque |
| `POSTGRES_FATURAMENTO_DB` | `faturamento` | Banco do serviço de Faturamento |
| `POSTGRES_FATURAMENTO_USER` | `korp` | Usuário do banco do Faturamento |
| `POSTGRES_FATURAMENTO_PASSWORD` | `korp` | Senha do banco do Faturamento |

O `.env` está no `.gitignore` e nunca vai para o repositório.

---

## Stack

| Camada | Tecnologia |
|---|---|
| Backend | .NET 10, ASP.NET Core Minimal APIs, EF Core 10, FluentValidation, Polly, Serilog, QuestPDF, YARP |
| Banco | PostgreSQL 16 (dois containers isolados) |
| Frontend | Angular 22 (standalone, zoneless), Angular Material, RxJS 7 |
| Testes | xUnit, FluentAssertions, Testcontainers, WireMock.Net, Vitest |
| Infra | Docker Compose, nginx |

---

**Autor:** Arthur Roberto de Paula Neto
