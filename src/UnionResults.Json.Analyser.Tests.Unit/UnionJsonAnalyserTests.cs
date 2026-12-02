namespace UnionResults.Json.Analyser.Tests.Unit;

public sealed class UnionJsonAnalyserTests
{
	[Test]
	public async Task NestedCollectionsStillRequireTheUnionConverter()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(List<List<Payload>> value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task ExplicitNeverIgnoreStillRequiresTheUnionConverter()
	{
		const string source = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public sealed class Envelope
			{
			    [JsonIgnore(Condition = JsonIgnoreCondition.Never)] public Payload Value { get; set; }
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task ExplicitAlwaysIgnoreDoesNotRequireTheUnionConverter()
	{
		const string source = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Payload(First);
			public sealed record First;
			public sealed class Envelope
			{
			    [JsonIgnore(Condition = JsonIgnoreCondition.Always)] public Payload Value { get; set; }
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	[Arguments("JsonSerializer.Serialize(value)")]
	[Arguments("JsonSerializer.Serialize<Payload>(value)")]
	[Arguments("JsonSerializer.Deserialize<Payload>(\"{}\")")]
	[Arguments("JsonSerializer.Serialize((object)value, typeof(Payload))")]
	[Arguments("JsonSerializer.Deserialize(\"{}\", typeof(Payload))")]
	[Arguments("JsonSerializer.SerializeAsync<Payload>(Stream.Null, value)")]
	[Arguments("JsonSerializer.DeserializeAsync<Payload>(Stream.Null)")]
	public async Task SerializerEntryPointsRequireTheConverter(string call)
	{
		string source = $$"""
			using System.IO;
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:Payload|}(First, Second);
			[UnionDiscriminator("first")] public sealed record First;
			[UnionDiscriminator("second")] public sealed record Second;
			public static class Consumer
			{
			    public static void Run(Payload value) { _ = {{call}}; }
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task RepeatedUsesReportOneWarningAtTheUnionDeclaration()
	{
		const string source = """
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static void Run(Payload value)
			    {
			        _ = JsonSerializer.Serialize(value);
			        _ = JsonSerializer.Deserialize<Payload>("{}");
			    }
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task TraversesPropertiesCollectionsAndCyclesToFindNestedUnions()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public sealed class Envelope
			{
			    public Envelope? Parent { get; set; }
			    public List<Payload[]> Values { get; set; } = new();
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task ExpandingRecursiveMembersReachOnlyExposedTypeArguments()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Text.Json;
			public union {|#0:Payload|}(First);
			public sealed record {|#1:First|};
			public sealed class Node<T>
			{
			    public T Value { get; set; }
			    public Node<List<T>> Left { get; set; }
			    public Node<T[]> Right { get; set; }
			}
			public static class Consumer
			{
			    public static string Run(Node<Payload> value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload"),
			UnionJsonTest.MissingDiscriminator(1, "First")).RunAsync();
	}

	[Test]
	public async Task RecursiveParameterRotationEventuallyExposesTheUnion()
	{
		const string source = """
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public sealed class Rotate<A, B, C>
			{
			    public A Value { get; set; }
			    public Rotate<B, C, A> Next { get; set; }
			}
			public static class Consumer
			{
			    public static string Run(Rotate<string, int, Payload> value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task UnusedAndIgnoredGenericArgumentsDoNotReachTheUnion()
	{
		const string source = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using System.Collections.Generic;
			public union Payload(First);
			public sealed record First;
			public sealed class Unused<T> { public int Value { get; set; } }
			public sealed class Unexposed<T> { public Unexposed<List<T>> Next { get; set; } }
			public sealed class Ignored<T>
			{
			    [JsonIgnore] public T Value { get; set; }
			    public Ignored<T[]> Next { get; set; }
			}
			public static class Consumer
			{
			    public static void Run(Unused<Payload> unused, Unexposed<Payload> unexposed, Ignored<Payload> ignored)
			    {
			        _ = JsonSerializer.Serialize(unused);
			        _ = JsonSerializer.Serialize(unexposed);
			        _ = JsonSerializer.Serialize(ignored);
			    }
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task DifferentConstructedRootsShareReachabilityWithoutSuppressingUnions()
	{
		const string source = """
			using System.Collections.Generic;
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:FirstPayload|}(FirstCase);
			public union {|#1:SecondPayload|}(SecondCase);
			[UnionDiscriminator("first")] public sealed record FirstCase;
			[UnionDiscriminator("second")] public sealed record SecondCase;
			public class Base<T> { public List<T[]> Values { get; set; } }
			public sealed class Envelope<T> : Base<T> { }
			public static class Consumer
			{
			    public static void Run(Envelope<FirstPayload> first, Envelope<SecondPayload> second)
			    {
			        _ = JsonSerializer.Serialize(first);
			        _ = JsonSerializer.Serialize(second);
			    }
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "FirstPayload"),
			UnionJsonTest.MissingConverter(1, "SecondPayload")).RunAsync();
	}

	[Test]
	public async Task NestedTypeCanExposeItsContainingTypeArgument()
	{
		const string source = """
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public sealed class Outer<T>
			{
			    public sealed class Inner { public T Value { get; set; } }
			}
			public static class Consumer
			{
			    public static string Run(Outer<Payload>.Inner value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task CollectionWhoseElementIsItselfConverges()
	{
		const string source = """
			using System;
			using System.Collections;
			using System.Collections.Generic;
			using System.Text.Json;
			public union Payload(First);
			public sealed record First;
			public sealed class RecursiveCollection : IEnumerable<RecursiveCollection>
			{
			    public IEnumerator<RecursiveCollection> GetEnumerator() => throw new NotImplementedException();
			    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
			}
			public static class Consumer
			{
			    public static string Run(RecursiveCollection value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task ConfiguredUnionRequiresDiscriminatorsEvenWithoutASerializerCall()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(First, Second);
			public sealed record {|#0:First|};
			[UnionDiscriminator("second")] public sealed record Second;
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingDiscriminator(0, "First")).RunAsync();
	}

	[Test]
	public async Task SerializedUnconfiguredUnionReportsBothMissingAttributes()
	{
		const string source = """
			using System.Text.Json;
			public union {|#0:Payload|}(First);
			public sealed record {|#1:First|};
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload"),
			UnionJsonTest.MissingDiscriminator(1, "First")).RunAsync();
	}

	[Test]
	public async Task FullyConfiguredUnionDoesNotWarn()
	{
		const string source = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(First);
			[UnionDiscriminator("stable-first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task CustomTypeConverterHidesUnionPayload()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Payload(First);
			public sealed record First;
			[JsonConverter(typeof(EnvelopeConverter))]
			public sealed class Envelope { public Payload Hidden { get; set; } }
			public sealed class EnvelopeConverter : JsonConverter<Envelope>
			{
			    public override Envelope? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new();
			    public override void Write(Utf8JsonWriter writer, Envelope value, JsonSerializerOptions options) => writer.WriteNullValue();
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task DerivedConverterAttributeHidesUnionPayload()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Payload(First);
			public sealed record First;
			[EnvelopeConverter]
			public sealed class Envelope { public Payload Hidden { get; set; } }
			public sealed class EnvelopeConverterAttribute : JsonConverterAttribute
			{
			    public override JsonConverter CreateConverter(Type typeToConvert) => new EnvelopeConverter();
			}
			public sealed class EnvelopeConverter : JsonConverter<Envelope>
			{
			    public override Envelope? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new();
			    public override void Write(Utf8JsonWriter writer, Envelope value, JsonSerializerOptions options) => writer.WriteNullValue();
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task CustomMemberConvertersHidePropertyAndIncludedFieldPayloads()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Payload(First);
			public sealed record First;
			public sealed class Envelope
			{
			    [JsonConverter(typeof(PayloadConverter))] public Payload Property { get; set; }
			    [JsonInclude, JsonConverter(typeof(PayloadConverter))] public Payload Field;
			}
			public sealed class PayloadConverter : JsonConverter<Payload>
			{
			    public override Payload Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotImplementedException();
			    public override void Write(Utf8JsonWriter writer, Payload value, JsonSerializerOptions options) => writer.WriteNullValue();
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task CustomConverterCutsGenericParameterFlow()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Payload(First);
			public sealed record First;
			[JsonConverter(typeof(BoxConverter))]
			public sealed class Box<T> { public T Value { get; set; } }
			public sealed class BoxConverter : JsonConverter<Box<Payload>>
			{
			    public override Box<Payload>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new();
			    public override void Write(Utf8JsonWriter writer, Box<Payload> value, JsonSerializerOptions options) => writer.WriteNullValue();
			}
			public static class Consumer
			{
			    public static string Run(Box<Payload> value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task OurConverterStillExposesUnionCases()
	{
		const string source = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			public sealed record {|#1:Case|}(Nested Value);
			public union {|#0:Nested|}(NestedCase);
			[UnionDiscriminator("nested")] public sealed record NestedCase;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Nested"),
			UnionJsonTest.MissingDiscriminator(1, "Case")).RunAsync();
	}

	[Test]
	public async Task ExplicitSerializerCallsInsideCustomConverterAreAnalysed()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			public union {|#0:ReadPayload|}(ReadCase);
			public union {|#1:WritePayload|}(WriteCase);
			[UnionDiscriminator("read")] public sealed record ReadCase;
			[UnionDiscriminator("write")] public sealed record WriteCase;
			[JsonConverter(typeof(EnvelopeConverter))]
			public sealed class Envelope { public WritePayload Hidden { get; set; } }
			public sealed class EnvelopeConverter : JsonConverter<Envelope>
			{
			    public override Envelope? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
			    {
			        _ = JsonSerializer.Deserialize<ReadPayload>(ref reader, options);
			        return new();
			    }
			    public override void Write(Utf8JsonWriter writer, Envelope value, JsonSerializerOptions options) =>
			        JsonSerializer.Serialize(writer, value.Hidden, options);
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "ReadPayload"),
			UnionJsonTest.MissingConverter(1, "WritePayload")).RunAsync();
	}

	[Test]
	public async Task DirectConverterInvocationDoesNotExposeHiddenPayload()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Payload(First);
			public sealed record First;
			[JsonConverter(typeof(EnvelopeConverter))]
			public sealed class Envelope { public Payload Hidden { get; set; } }
			public sealed class EnvelopeConverter : JsonConverter<Envelope>
			{
			    public override Envelope? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
			    {
			        JsonConverter<Payload> converter = (JsonConverter<Payload>)options.GetConverter(typeof(Payload));
			        _ = converter.Read(ref reader, typeof(Payload), options);
			        return new();
			    }
			    public override void Write(Utf8JsonWriter writer, Envelope value, JsonSerializerOptions options)
			    {
			        JsonConverter<Payload> converter = (JsonConverter<Payload>)options.GetConverter(typeof(Payload));
			        converter.Write(writer, value.Hidden, options);
			    }
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task DirectUnionStillRequiresOurConverterWhenAnotherIsDeclared()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(PayloadConverter))]
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public sealed class PayloadConverter : JsonConverter<Payload>
			{
			    public override Payload Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => throw new NotImplementedException();
			    public override void Write(Utf8JsonWriter writer, Payload value, JsonSerializerOptions options) => writer.WriteNullValue();
			}
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task BaseTypeConverterDoesNotHideInheritedMembersOfDerivedType()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			[JsonConverter(typeof(BaseConverter))]
			public class Base<T> { public T Value { get; set; } }
			public sealed class Derived : Base<Payload> { }
			public sealed class BaseConverter : JsonConverter<Base<Payload>>
			{
			    public override Base<Payload>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new();
			    public override void Write(Utf8JsonWriter writer, Base<Payload> value, JsonSerializerOptions options) => writer.WriteNullValue();
			}
			public static class Consumer
			{
			    public static string Run(Derived value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task UnusedUnionAndUnrelatedSerializeMethodDoNotWarn()
	{
		const string source = """
			public union Payload(First);
			public sealed record First;
			public static class JsonSerializer
			{
			    public static string Serialize(Payload value) => "";
			}
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task IgnoredAndPrivatePropertiesDoNotIntroduceSerializerRequirements()
	{
		const string source = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Payload(First);
			public sealed record First;
			public sealed class Envelope
			{
			    [JsonIgnore] public Payload Ignored { get; set; }
			    private Payload Hidden { get; set; }
			}
			public static class Consumer
			{
			    public static string Run(Envelope value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task WarningsCanBeSuppressedWithPragma()
	{
		const string source = """
			using System.Text.Json;
			#pragma warning disable URJ001, URJ002
			public union Payload(First);
			public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}
}
