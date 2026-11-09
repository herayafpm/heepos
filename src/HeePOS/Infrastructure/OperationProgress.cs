namespace HeePOS.Infrastructure;

public sealed record OperationProgress(string Message, int? Percent = null);
