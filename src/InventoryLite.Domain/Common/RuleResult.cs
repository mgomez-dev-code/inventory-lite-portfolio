namespace InventoryLite.Domain.Common;

public sealed record RuleResult<T>(T? Value, IReadOnlyList<string> Errors) where T : class
{
    public bool IsSuccess => Errors.Count == 0;
    public static RuleResult<T> Success(T value) => new(value, []);
    public static RuleResult<T> Failure(params string[] errors) => new(null, errors);
}
