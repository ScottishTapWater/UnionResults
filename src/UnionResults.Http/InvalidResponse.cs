using System.Net;
using System.Text.Json;

namespace UnionResults.Http;

/// <summary>The successful response body could not be read as the expected JSON value.</summary>
public sealed record InvalidResponse(HttpStatusCode Code, JsonException Cause);
