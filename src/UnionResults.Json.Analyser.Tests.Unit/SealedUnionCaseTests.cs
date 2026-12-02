using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace UnionResults.Json.Analyser.Tests.Unit;

public sealed class SealedUnionCaseTests
{
	[Test]
	[Arguments("class")]
	[Arguments("record")]
	public async Task ConfiguredUnionWarnsAndFixesUnsealedCase(string declarationKind)
	{
		string source = $$"""
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			[UnionDiscriminator("case")]
			public {{declarationKind}} {|#0:Case|}
			{
			}
			""";
		string fixedSource = $$"""
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			[UnionDiscriminator("case")]
			public sealed {{declarationKind}} Case
			{
			}
			""";

		await UnionJsonTest.Fix(source, fixedSource, UnionJsonTest.UnsealedCase(0, "Case")).RunAsync();
	}

	[Test]
	public async Task SerialisedGenericCaseWarnsOnceAcrossUnionsAndCalls()
	{
		const string source = """
			using System.Text.Json;
			using UnionResults.Json;
			public union {|#0:First|}(Case<string>);
			public union {|#1:Second|}(Case<int>);
			[UnionDiscriminator("case")] public record {|#2:Case|}<T>(T Value);
			public static class Consumer
			{
			    public static void Run(First first, Second second)
			    {
			        _ = JsonSerializer.Serialize(first);
			        _ = JsonSerializer.Serialize(second);
			        _ = JsonSerializer.Deserialize<First>("{}");
			    }
			}
			""";

		await UnionJsonTest.Analyse(source, UnionJsonTest.MissingConverter(0, "First"),
			UnionJsonTest.MissingConverter(1, "Second"), UnionJsonTest.UnsealedCase(2, "Case")).RunAsync();
	}

	[Test]
	public async Task SealedClassesAndValueTypeCasesNeedNoWarning()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(ClassCase, RecordCase, StructCase, RecordStructCase);
			[UnionDiscriminator("class")] public sealed class ClassCase { }
			[UnionDiscriminator("record")] public sealed record RecordCase;
			[UnionDiscriminator("struct")] public struct StructCase { }
			[UnionDiscriminator("record-struct")] public record struct RecordStructCase;
			""";

		await UnionJsonTest.Analyse(source).RunAsync();
	}

	[Test]
	public async Task UnusedAndCustomConvertedPayloadsNeedNoSealingWarning()
	{
		const string source = """
			using System;
			using System.Text.Json;
			using System.Text.Json.Serialization;
			public union Unused(UnusedCase);
			public record UnusedCase;
			public union Hidden(HiddenCase);
			public record HiddenCase;
			[JsonConverter(typeof(EnvelopeConverter))]
			public sealed class Envelope { public Hidden Value { get; set; } }
			public sealed class EnvelopeConverter : JsonConverter<Envelope>
			{
			    public override Envelope Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new();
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
	public async Task SealFixPreservesPartialGenericRecord()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case<string>);
			[UnionDiscriminator("case")]
			public partial record {|#0:Case|}<T>(T Value);
			public partial record Case<T> { }
			""";
		const string fixedSource = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case<string>);
			[UnionDiscriminator("case")]
			public sealed partial record Case<T>(T Value);
			public partial record Case<T> { }
			""";

		await UnionJsonTest.Fix(source, fixedSource, UnionJsonTest.UnsealedCase(0, "Case")).RunAsync();
	}

	[Test]
	public async Task AbstractCaseWarnsWithoutOfferingAnInvalidSealedFix()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			[UnionDiscriminator("case")] public abstract record {|#0:Case|};
			""";

		await UnionJsonTest.Fix(source, source, UnionJsonTest.UnsealedCase(0, "Case")).RunAsync();
	}

	[Test]
	[Arguments("public virtual void Run() { }")]
	[Arguments("public virtual int Value => 1;")]
	[Arguments("public virtual event System.Action? Changed { add { } remove { } }")]
	public async Task DeclaredVirtualMemberWarnsWithoutOfferingSealFix(string member)
	{
		string source = $$"""
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			[UnionDiscriminator("case")] public class {|#0:Case|}
			{
			    {{member}}
			}
			""";

		await UnionJsonTest.Fix(source, source, UnionJsonTest.UnsealedCase(0, "Case")).RunAsync();
	}

	[Test]
	public async Task VirtualMemberInAnotherPartialDeclarationWithholdsSealFix()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			[UnionDiscriminator("case")] public partial class {|#0:Case|} { }
			public partial class Case { public virtual void Run() { } }
			""";

		await UnionJsonTest.Fix(source, source, UnionJsonTest.UnsealedCase(0, "Case")).RunAsync();
	}

	[Test]
	public async Task ExistingSubclassInAnotherDocumentWithholdsSealFix()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case<int>);
			[UnionDiscriminator("case")] public class {|#0:Case|}<T> { }
			""";
		const string derivedSource = "public sealed class Derived : Case<int> { }";
		CSharpCodeFixTest<UnionJsonAnalyser, UnionJsonCodeFixProvider, DefaultVerifier> test =
			UnionJsonTest.Fix(source, source, UnionJsonTest.UnsealedCase(0, "Case"));
		test.TestState.Sources.Add(derivedSource);
		test.FixedState.Sources.Add(derivedSource);

		await test.RunAsync();
	}

	[Test]
	public async Task OverrideOnlyCaseStillOffersSealFix()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			public abstract class Base { public abstract int Value { get; } }
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			[UnionDiscriminator("case")] public class {|#0:Case|} : Base
			{
			    public override int Value => 1;
			}
			""";
		const string fixedSource = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			public abstract class Base { public abstract int Value { get; } }
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(Case);
			[UnionDiscriminator("case")]
			public sealed class Case : Base
			{
			    public override int Value => 1;
			}
			""";

		await UnionJsonTest.Fix(source, fixedSource, UnionJsonTest.UnsealedCase(0, "Case")).RunAsync();
	}
}
