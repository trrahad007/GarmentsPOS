namespace GarmentsPOS.Application.Common.Results;

/// <summary>A business-rule failure the user can act on (shown as a form error or toast). Not for bugs.</summary>
public sealed record Error(string Code, string Message);

/// <summary>Outcome of an operation that can fail for expected business reasons.</summary>
public class Result
{
    protected Result(IReadOnlyList<Error> errors) => Errors = errors;

    public IReadOnlyList<Error> Errors { get; }

    public bool IsSuccess => Errors.Count == 0;

    public bool IsFailure => !IsSuccess;

    public static Result Success() => new([]);

    public static Result Fail(Error error) => new([error]);

    public static Result Fail(IEnumerable<Error> errors)
    {
        var list = errors.ToList();
        return list.Count == 0
            ? throw new ArgumentException("A failed result needs at least one error.", nameof(errors))
            : new Result(list);
    }

    public static Result Fail(string code, string message) => Fail(new Error(code, message));
}

/// <summary>Outcome carrying a value on success.</summary>
public sealed class Result<T> : Result
{
    private readonly T? _value;

    private Result(T value)
        : base([]) => _value = value;

    private Result(IReadOnlyList<Error> errors)
        : base(errors)
    {
    }

    /// <summary>The value. Reading it from a failed result is a bug and throws.</summary>
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("A failed result has no value.");

    public static Result<T> Success(T value) => new(value);

    public static new Result<T> Fail(Error error) => new([error]);

    public static new Result<T> Fail(string code, string message) => Fail(new Error(code, message));

    public static new Result<T> Fail(IEnumerable<Error> errors)
    {
        var list = errors.ToList();
        return list.Count == 0
            ? throw new ArgumentException("A failed result needs at least one error.", nameof(errors))
            : new Result<T>(list);
    }
}
