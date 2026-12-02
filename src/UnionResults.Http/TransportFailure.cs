namespace UnionResults.Http;

/// <summary>The HTTP request failed in transit or timed out.</summary>
public sealed record TransportFailure(Exception Cause);
