using FluentValidation;
using Korp.Compartilhado.Erros;
using Korp.Compartilhado.Observabilidade;
using Korp.Estoque.Api;
using Korp.Estoque.Application;
using Korp.Estoque.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((contexto, config) => config
    .ReadFrom.Configuration(contexto.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(outputTemplate:
        "[{Timestamp:HH:mm:ss} {Level:u3}] [{CorrelationId}] {Message:lj}{NewLine}{Exception}"));

builder.Services.AddDbContext<EstoqueDbContext>(opcoes =>
    opcoes.UseNpgsql(builder.Configuration.GetConnectionString("Estoque")));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddProblemDetails();
builder.Services.AddValidatorsFromAssemblyContaining<CriarProdutoValidador>();
builder.Services.AddScoped<ServicoDeReserva>();

var app = builder.Build();

// Ordem importa: correlation ID antes do handler de erro, para que o
// identificador já exista quando uma exceção for traduzida.
app.UseCorrelationId();
app.UseMiddlewareDeErro();

app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/health", () => Results.Ok(new { status = "ok", servico = "estoque" }));
app.MapEndpointsDeProduto();
app.MapEndpointsDeReserva();

// Migrations aplicadas no startup: um `docker compose up` deixa o sistema pronto.
if (!app.Environment.IsEnvironment("Testing"))
{
    using var escopo = app.Services.CreateScope();
    await escopo.ServiceProvider.GetRequiredService<EstoqueDbContext>().Database.MigrateAsync();
}

app.Run();

// Torna a classe gerada visível para WebApplicationFactory nos testes.
public partial class Program;
