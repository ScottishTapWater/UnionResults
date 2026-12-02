using System.Text.Json.Serialization;

using UnionResults.Json;

namespace UnionResults;

/// <summary>Contains either a successful value or an expected error value.</summary>
/// <typeparam name="TValue">The successful value type.</typeparam>
/// <typeparam name="TError">The expected error value type.</typeparam>
/// <remarks>
/// Use <see cref="Failure{TError}"/> for an error the caller can handle as a value.
/// Use an error value for operational failures, including timeouts and network failures, when callers can handle them.
/// JSON conversion is configured on this union; callers do not need to register a converter.
/// The default union value has no active case and cannot be serialized by this converter.
/// </remarks>
[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
public union Result<TValue, TError>(Success<TValue>, Failure<TError>);

/// <summary>Contains the value returned by a successful operation.</summary>
/// <typeparam name="TValue">The successful value type.</typeparam>
/// <param name="Value">The value returned by the operation.</param>
[UnionDiscriminator("success")]
public sealed record Success<TValue>(TValue Value);

/// <summary>Contains an expected error returned by an operation.</summary>
/// <typeparam name="TError">The expected error value type.</typeparam>
/// <param name="Error">The error the caller can handle without treating it as an exception.</param>
[UnionDiscriminator("failure")]
public sealed record Failure<TError>(TError Error);
