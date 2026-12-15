namespace LinkEasy.Models;

public sealed record OperationResult(bool Succeeded, string Message, string? Details = null)
{
    public static OperationResult Success(string message, string? details = null) =>
        new(true, message, details);

    public static OperationResult Failure(string message, string? details = null) =>
        new(false, message, details);
}

public sealed record OperationProgress(string Stage, double Percent);
