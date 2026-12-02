using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnionResults.Json;

internal sealed class DiscriminatedUnionJsonConverter<TUnion> : JsonConverter<TUnion>
{
	private readonly IReadOnlyDictionary<string, (Type Type, ConstructorInfo Constructor)> _byDiscriminator;
	private readonly IReadOnlyDictionary<Type, string> _byType;
	private readonly PropertyInfo _valueProperty;

	public DiscriminatedUnionJsonConverter()
	{
		Dictionary<string, (Type, ConstructorInfo)> byDiscriminator = new(StringComparer.Ordinal);
		Dictionary<Type, string> byType = [];
		foreach (ConstructorInfo constructor in typeof(TUnion).GetConstructors())
		{
			if (constructor.GetParameters() is not [var parameter])
			{
				throw new InvalidOperationException($"{typeof(TUnion)} is not a standard native union.");
			}

			Type caseType = parameter.ParameterType;
			string discriminator = caseType.GetCustomAttribute<UnionDiscriminatorAttribute>()?.Value
				?? throw new InvalidOperationException($"{caseType} has no union discriminator.");
			if (!byDiscriminator.TryAdd(discriminator, (caseType, constructor)))
			{
				throw new InvalidOperationException($"{typeof(TUnion)} has duplicate union discriminator '{discriminator}'.");
			}
			byType.Add(caseType, discriminator);
		}

		_byDiscriminator = byDiscriminator;
		_byType = byType;
		_valueProperty = typeof(TUnion).GetProperty("Value")
			?? throw new InvalidOperationException($"{typeof(TUnion)} has no union value property.");
	}

	public override TUnion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		using JsonDocument document = JsonDocument.ParseValue(ref reader);
		JsonElement root = document.RootElement;
		if (root.ValueKind != JsonValueKind.Object
			|| !root.TryGetProperty("type", out JsonElement type)
			|| type.ValueKind != JsonValueKind.String
			|| !root.TryGetProperty("value", out JsonElement payload))
		{
			throw new JsonException("Expected a union object with 'type' and 'value'.");
		}

		string discriminator = type.GetString()!;
		if (!_byDiscriminator.TryGetValue(discriminator, out (Type Type, ConstructorInfo Constructor) selected))
		{
			throw new JsonException($"Unknown union discriminator '{discriminator}'.");
		}

		object? caseValue = payload.Deserialize(selected.Type, options);
		if (caseValue is null)
		{
			throw new JsonException("A union case cannot be null.");
		}
		return (TUnion)selected.Constructor.Invoke([caseValue]);
	}

	public override void Write(Utf8JsonWriter writer, TUnion value, JsonSerializerOptions options)
	{
		object? caseValue = _valueProperty.GetValue(value);
		if (caseValue is null)
		{
			throw new JsonException("A union has no active case.");
		}

		Type caseType = caseValue.GetType();
		if (!_byType.TryGetValue(caseType, out string? discriminator))
		{
			throw new JsonException($"{caseType} is not a case of {typeof(TUnion)}.");
		}

		writer.WriteStartObject();
		writer.WriteString("type", discriminator);
		writer.WritePropertyName("value");
		JsonSerializer.Serialize(writer, caseValue, caseType, options);
		writer.WriteEndObject();
	}
}
