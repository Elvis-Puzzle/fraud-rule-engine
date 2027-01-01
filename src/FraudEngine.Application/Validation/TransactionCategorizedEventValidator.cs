using FluentValidation;
using FraudEngine.Application.Contracts;

namespace FraudEngine.Application.Validation;

public sealed class TransactionCategorizedEventValidator : AbstractValidator<TransactionCategorizedEvent>
{
    public TransactionCategorizedEventValidator()
    {
        RuleFor(e => e.TransactionId).NotEmpty();
        RuleFor(e => e.AccountId).NotEmpty();
        RuleFor(e => e.CustomerId).NotEmpty();
        RuleFor(e => e.Amount).GreaterThan(0);
        RuleFor(e => e.Currency).NotEmpty().Length(3);
        RuleFor(e => e.Category).NotEmpty();
        RuleFor(e => e.CountryCode).NotEmpty().Length(2);
        RuleFor(e => e.OccurredAt).NotEqual(default(DateTimeOffset));
    }
}
