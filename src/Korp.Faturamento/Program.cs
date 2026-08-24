using FluentValidation;
using Korp.Compartilhado.Erros;
using Korp.Compartilhado.Observabilidade;
using Korp.Faturamento.Api;
using Korp.Faturamento.Application;
using Korp.Faturamento.Infrastructure;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Infrastructure;
using Serilog;

// Sem esta linha o QuestPDF lança em runtime na primeira geração de PDF.
QuestPDF.Settings.License = LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((contexto, config) => config
    .ReadFrom.Configuration(contexto.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate:
        "[{Timestamp:HH:mm:ss} {Level:u3}] [{CorrelationId}] {Message:lj}{NewLine}{Exception}"));

builder.Services.AddDbContext<FaturamentoDbContext>(opcoes =>
    opcoes.UseNpgsql(builder.Configuration.GetConnectionString("Faturamento")));

builder.Services.AddValidatorsFromAssemblyContaining<CriarNotaValidador>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddHttpContextAccessor();

builder.Services.AddClienteDeEstoque(builder.Configuration);
// builder.Services.AddScoped<ServicoDeImpressao>();   // Task 5
// builder.Services.AddSingleton<GeradorDePdf>();      // Task 7

var app = builder.Build();

// Ordem importa: correlation ID antes do handler de erro, para que o
// identificador já exista quando uma exceção for traduzida.
app.UseCorrelationId();
app.UseMiddlewareDeErro();

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/health", () => Results.Ok(new { status = "ok", servico = "faturamento" }));
app.MapEndpointsDeNota();

// Migrations aplicadas no startup: um `docker compose up` deixa o sistema pronto.
if (!app.Environment.IsEnvironment("Testing"))
{
    using var escopo = app.Services.CreateScope();
    await escopo.ServiceProvider.GetRequiredService<FaturamentoDbContext>().Database.MigrateAsync();
}

app.Run();

// Torna a classe gerada visível para WebApplicationFactory nos testes.
public partial class Program;
