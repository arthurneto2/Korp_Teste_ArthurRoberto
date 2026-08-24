using FluentValidation;

namespace Korp.Faturamento.Application;

public sealed class CriarNotaValidador : AbstractValidator<CriarNotaRequisicao>
{
    public CriarNotaValidador()
    {
        RuleFor(x => x.Itens).NotEmpty()
            .WithMessage("A nota fiscal deve conter ao menos um item.");

        RuleForEach(x => x.Itens).ChildRules(item =>
        {
            item.RuleFor(i => i.ProdutoId).NotEmpty()
                .WithMessage("Cada item deve referenciar um produto.");
            item.RuleFor(i => i.Quantidade).GreaterThan(0)
                .WithMessage("A quantidade de cada item deve ser maior que zero.");
        });

        RuleFor(x => x.Itens)
            .Must(itens => itens.Select(i => i.ProdutoId).Distinct().Count() == itens.Count)
            .WithMessage("A nota não pode repetir o mesmo produto em itens diferentes.");
    }
}
