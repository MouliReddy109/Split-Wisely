using Finloop.Application.DTOs;
using Finloop.Application.Validators;
using Finloop.Infrastructure.Services;
using Xunit;

namespace Finloop.UnitTests;

public class SecurityAndValidationTests
{
    [Fact]
    public void Sha256_ProducesDeterministicHash()
    {
        var h1 = CryptoHelper.Sha256("my-secret-token");
        var h2 = CryptoHelper.Sha256("my-secret-token");
        Assert.Equal(h1, h2);
        Assert.NotEqual("my-secret-token", h1);
    }

    [Fact]
    public void ExpenseValidator_RejectsMismatchedSplitTotals()
    {
        var validator = new CreateExpenseValidator();
        var req = new CreateExpenseRequest(Guid.NewGuid(), Guid.NewGuid(), "Dinner", "Food", 10000, "INR", DateTime.UtcNow, null,
            new List<ExpenseSplitDto> { new(Guid.NewGuid(), 4000, 10000), new(Guid.NewGuid(), 4000, 0) });
        Assert.False(validator.Validate(req).IsValid);
    }
}