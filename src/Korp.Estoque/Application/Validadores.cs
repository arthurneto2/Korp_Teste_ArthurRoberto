using FluentValidation;

namespace Korp.Estoque.Application;

public sealed class CriarProdutoValidador : AbstractValidator<CriarProdutoRequisicao>
{
    public CriarProdutoValidador()
    {
        RuleFor(x => x.Codigo).NotEmpty().MaximumLength(50)
            .WithMessage("O código do produto é obrigatório e deve ter no máximo 50 caracteres.");
        RuleFor(x => x.Descricao).NotEmpty().MaximumLength(200)
            .WithMessage("A descrição do produto é obrigatória e deve ter no máximo 200 caracteres.");
        RuleFor(x => x.Saldo).GreaterThanOrEqualTo(0)
            .WithMessage("O saldo inicial não pode ser negativo.");
    }
}

public sealed class AtualizarProdutoValidador : AbstractValidator<AtualizarProdutoRequisicao>
{
    public AtualizarProdutoValidador()
    {
        RuleFor(x => x.Descricao).NotEmpty().MaximumLength(200)
            .WithMessage("A descrição do produto é obrigatória e deve ter no máximo 200 caracteres.");
    }
}

public sealed class ReservaValidador : AbstractValidator<ReservaRequisicao>
{
    public ReservaValidador()
    {
        RuleFor(x => x.NotaFiscalId).NotEmpty();
        RuleFor(x => x.Itens).NotEmpty().WithMessage("A reserva deve conter ao menos um item.");
        RuleForEach(x => x.Itens).ChildRules(item =>
        {
            item.RuleFor(i => i.ProdutoId).NotEmpty();
            item.RuleFor(i => i.Quantidade).GreaterThan(0)
                .WithMessage("A quantidade de cada item deve ser maior que zero.");
        });
        RuleFor(x => x.Itens).Must(itens => itens.Select(i => i.ProdutoId).Distinct().Count() == itens.Count)
            .WithMessage("A reserva não pode repetir o mesmo produto.");
    }
}
