using GarmentsPOS.Application.Common.Results;

namespace GarmentsPOS.UnitTests.Common;

public sealed class ResultTests
{
    [Fact]
    public void Success_has_no_errors()
    {
        var result = Result.Success();

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Failure_carries_its_errors()
    {
        var result = Result.Fail("stock.insufficient", "Only 2 left.");

        Assert.True(result.IsFailure);
        Assert.Equal(new Error("stock.insufficient", "Only 2 left."), Assert.Single(result.Errors));
    }

    [Fact]
    public void A_failure_needs_at_least_one_error()
    {
        Assert.Throws<ArgumentException>(() => Result.Fail([]));
    }

    [Fact]
    public void Typed_success_exposes_its_value_and_failure_does_not()
    {
        Assert.Equal(42, Result<int>.Success(42).Value);
        Assert.Throws<InvalidOperationException>(() => Result<int>.Fail("x", "y").Value);
    }
}
