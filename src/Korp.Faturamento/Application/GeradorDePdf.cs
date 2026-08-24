using Korp.Faturamento.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Korp.Faturamento.Application;

public sealed class GeradorDePdf
{
    public byte[] Gerar(NotaFiscal nota) => Document.Create(documento =>
    {
        documento.Page(pagina =>
        {
            pagina.Size(PageSizes.A4);
            pagina.Margin(2, Unit.Centimetre);
            pagina.DefaultTextStyle(estilo => estilo.FontSize(10));

            pagina.Header().Column(coluna =>
            {
                coluna.Item().Text($"NOTA FISCAL Nº {nota.Numero:D6}")
                    .FontSize(18).Bold();
                coluna.Item().Text($"Emitida em {nota.ImpressaEm:dd/MM/yyyy HH:mm}");
                coluna.Item().PaddingTop(5).LineHorizontal(1);
            });

            pagina.Content().PaddingVertical(15).Table(tabela =>
            {
                tabela.ColumnsDefinition(colunas =>
                {
                    colunas.ConstantColumn(90);    // código
                    colunas.RelativeColumn();      // descrição
                    colunas.ConstantColumn(70);    // quantidade
                });

                tabela.Header(cabecalho =>
                {
                    cabecalho.Cell().Element(CelulaDeCabecalho).Text("Código");
                    cabecalho.Cell().Element(CelulaDeCabecalho).Text("Descrição");
                    cabecalho.Cell().Element(CelulaDeCabecalho).AlignRight().Text("Qtd.");
                });

                foreach (var item in nota.Itens)
                {
                    tabela.Cell().Element(Celula).Text(item.ProdutoCodigo);
                    tabela.Cell().Element(Celula).Text(item.ProdutoDescricao);
                    tabela.Cell().Element(Celula).AlignRight().Text(item.Quantidade.ToString());
                }
            });

            pagina.Footer().AlignCenter().Text(texto =>
            {
                texto.Span($"Total de itens: {nota.Itens.Sum(i => i.Quantidade)}   |   ");
                texto.Span("Documento gerado pelo sistema Korp");
            });
        });
    }).GeneratePdf();

    private static IContainer CelulaDeCabecalho(IContainer container) =>
        container.DefaultTextStyle(e => e.SemiBold())
                 .PaddingVertical(5).BorderBottom(1).BorderColor(Colors.Grey.Darken1);

    private static IContainer Celula(IContainer container) =>
        container.PaddingVertical(4).BorderBottom(1).BorderColor(Colors.Grey.Lighten2);
}
