using System.Net;

namespace UnionResults.Http;

/// <summary>The server returned an unsuccessful HTTP status.</summary>
public sealed record HttpFailure(HttpStatusCode Code);
