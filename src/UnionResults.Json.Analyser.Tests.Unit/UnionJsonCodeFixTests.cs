using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace UnionResults.Json.Analyser.Tests.Unit;

public sealed class UnionJsonCodeFixTests
{
	[Test]
	public async Task ReplacesExistingConverterOnAnotherPartialDeclaration()
	{
		const string source = """
			using System.Text.Json;
			using UnionResults.Json;
			public partial union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";
		const string fixedSource = """
			using System.Text.Json;
			using UnionResults.Json;
			public partial union Payload(First);
			[UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";
		const string otherDeclaration = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(JsonStringEnumConverter))]
			public partial union Payload;
			""";
		const string fixedOtherDeclaration = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public partial union Payload;
			""";
		CSharpCodeFixTest<UnionJsonAnalyser, UnionJsonCodeFixProvider, DefaultVerifier> test = UnionJsonTest.Fix(
				source, fixedSource, UnionJsonTest.MissingConverter(0, "Payload"));
		test.TestState.Sources.Add(("OtherDeclaration.cs", otherDeclaration));
		test.FixedState.Sources.Add(("OtherDeclaration.cs", fixedOtherDeclaration));

		await test.RunAsync();
	}

	[Test]
	public async Task AddsCompilableConverterAttributeWithoutAttributeNamespaceImports()
	{
		const string source = """
			using System.Text.Json;
			public union {|#0:Payload|}(First);
			[UnionResults.Json.UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";
		const string fixedSource = """
			using System.Text.Json;
			[System.Text.Json.Serialization.JsonConverter(typeof(UnionResults.Json.DiscriminatedUnionJsonConverterFactory))]
			public union Payload(First);
			[UnionResults.Json.UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Fix(source, fixedSource, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task AddsConverterAttributeToSerializedUnion()
	{
		const string source = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			public union {|#0:Payload|}(First);
			[UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";
		const string fixedSource = """
			using System.Text.Json;
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(First);
			[UnionDiscriminator("first")] public sealed record First;
			public static class Consumer
			{
			    public static string Run(Payload value) => JsonSerializer.Serialize(value);
			}
			""";

		await UnionJsonTest.Fix(source, fixedSource, UnionJsonTest.MissingConverter(0, "Payload")).RunAsync();
	}

	[Test]
	public async Task AddsCaseNameAsLiteralDiscriminator()
	{
		const string source = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(First);
			public sealed record {|#0:First|}(string Value);
			""";
		const string fixedSource = """
			using System.Text.Json.Serialization;
			using UnionResults.Json;
			[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
			public union Payload(First);
			[UnionDiscriminator("First")]
			public sealed record First(string Value);
			""";

		await UnionJsonTest.Fix(source, fixedSource, UnionJsonTest.MissingDiscriminator(0, "First")).RunAsync();
	}
}
