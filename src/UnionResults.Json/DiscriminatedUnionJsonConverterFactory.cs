using System.Runtime.CompilerServices;

using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnionResults.Json;

/// <summary>Creates discriminator-based JSON converters for native C# unions.</summary>
/// <remarks>
/// Apply <c>[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]</c> to a union whose
/// case types each declare <see cref="UnionDiscriminatorAttribute"/>. The factory supports native
/// unions with public case constructors and a <c>Value</c> property, including closed generic unions.
/// JSON contains a <c>type</c> discriminator and a <c>value</c> case payload.
/// Class cases must be sealed; derived instances of declared cases are not supported.
/// Missing or duplicate case discriminators prevent converter creation.
/// Unknown discriminators, null case payloads, and union values without an
/// active case cause <see cref="JsonException"/> during conversion.
/// </remarks>
public sealed class DiscriminatedUnionJsonConverterFactory : JsonConverterFactory
{
	/// <inheritdoc/>
	public override bool CanConvert(Type typeToConvert) => typeof(IUnion).IsAssignableFrom(typeToConvert);

	/// <inheritdoc/>
	public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
	{
		Type converterType = typeof(DiscriminatedUnionJsonConverter<>).MakeGenericType(typeToConvert);
		return (JsonConverter)Activator.CreateInstance(converterType)!;
	}
}
