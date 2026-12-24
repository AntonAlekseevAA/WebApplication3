using FluentValidation;
using OrderService.Application;
using OrderService.Contracts;

namespace WebApplication3.Validators
{
    public class CreateOrderRequestValidator : AbstractValidator<CreateOrderApiRequest>
    {
        public CreateOrderRequestValidator()
        {
            RuleFor(x => x.UserId).NotEmpty();
            RuleFor(x => x.ProductId).NotEmpty();
            RuleFor(x => x.Quantity).GreaterThan(0);
            RuleFor(x => x.IdempotencyKey).NotEmpty();
            RuleFor(x => x.Category).NotEmpty();
            RuleFor(x => x.Text).NotEmpty();
        }
    }
}