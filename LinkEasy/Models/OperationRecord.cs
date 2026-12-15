namespace LinkEasy.Models;

public sealed record OperationRecord(
    string OperationType,
    string Source,
    string Destination,
    DateTimeOffset Date,
    string Status,
    string Details);
