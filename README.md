[![Release workflow](https://img.shields.io/github/actions/workflow/status/ScottishTapWater/UnionResults/cd.yml?style=for-the-badge&branch=main)](https://github.com/ScottishTapWater/UnionResults/actions/workflows/cd.yml)
![Top language](https://img.shields.io/github/languages/top/ScottishTapWater/UnionResults?style=for-the-badge)
[![Licence](https://img.shields.io/github/license/ScottishTapWater/UnionResults?style=for-the-badge)](LICENSE)
[![NuGet version including prereleases](https://img.shields.io/nuget/vpre/UnionResults?style=for-the-badge)](https://www.nuget.org/packages/UnionResults)
[![NuGet downloads](https://img.shields.io/nuget/dt/UnionResults?style=for-the-badge)](https://www.nuget.org/packages/UnionResults)
![Made in Scotland](https://raw.githubusercontent.com/ScottishTapWater/custom-badges/master/made-in/made-in-scotland.svg)

---

# UnionResults

Represent a successful value or an expected failure as a native C# union. The runtime packages target .NET 11.

| Package | Purpose |
| --- | --- |
| [UnionResults](https://www.nuget.org/packages/UnionResults) | Use `Result<TValue, TError>` and match its success and failure cases. |
| [UnionResults.Http](https://www.nuget.org/packages/UnionResults.Http) | Send requests with `HttpClient` and inspect HTTP, transport and JSON failures as values. |
| [UnionResults.Json](https://www.nuget.org/packages/UnionResults.Json) | Serialise attributed native unions with System.Text.Json. Included as a dependency of UnionResults. |
| [UnionResults.Json.Analyser](https://www.nuget.org/packages/UnionResults.Json.Analyser) | Detect missing JSON configuration and apply fixes in your IDE. |

## Match a result

```csharp
using UnionResults;

Result<int, string> result = new Success<int>(42);
string message = result switch
{
    Success<int> success => $"Received {success.Value}",
    Failure<string> failure => failure.Error
};
```

## Send an HTTP request

```csharp
using UnionResults;
using UnionResults.Http;

Result<int, HttpError> result = await client.GetJson<int>(uri, cancellationToken);
```

Use `GetJson<TResponse>` and `PostJson<TRequest, TResponse>` for a non-null JSON response. Inspect `HttpFailure.Code` for an unsuccessful HTTP status, `TransportFailure.Cause` for transport errors and timeouts, and `InvalidResponse` for a successful status with an invalid JSON body. Cancelling the caller’s token cancels the operation.

Use `GetResponse`, `PostResponse`, `PutResponse`, `PatchResponse`, `DeleteResponse` or `SendResponse` when you need the original response. The caller disposes each successful response. Pass `HttpCompletionOption.ResponseHeadersRead` to `GetResponse` or `SendResponse` to read a streamed body.

## Serialise a union

`JsonSerializer.Serialize(result)` on a successful `Result<int, string>` uses the envelope `{"type":"success","value":{"Value":42}}` with the default serializer options. The failure discriminator is `failure`. An uninitialised union has no case to serialise.

To use the same format for your own union, give each case a stable discriminator and apply the converter to the union.

```csharp
using System.Text.Json.Serialization;
using UnionResults.Json;

[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
public union Status(Ready, Pending);

[UnionDiscriminator("ready")]
public sealed record Ready(int Count);

[UnionDiscriminator("pending")]
public sealed record Pending();
```

Install the analyser in projects that declare or serialise unions. Its fixes add the converter (`URJ001`), add a case discriminator (`URJ002`) and seal a case class (`URJ003`). Choose discriminator values before persisting JSON or sharing it with another application.
