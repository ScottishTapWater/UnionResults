using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace UnionResults.Json.Analyser.Tests.Unit;

internal static class UnionJsonTest
{
	private static readonly MetadataReference[] _frameworkReferences = Directory
		.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "refs"), "*.dll")
		.Select(path => MetadataReference.CreateFromFile(path))
		.ToArray();

	public static CSharpAnalyzerTest<UnionJsonAnalyser, DefaultVerifier> Analyse(string source, params DiagnosticResult[] diagnostics)
	{
		CSharpAnalyzerTest<UnionJsonAnalyser, DefaultVerifier> test = new() { TestCode = source };
		Configure(test);
		test.ExpectedDiagnostics.AddRange(diagnostics);
		return test;
	}

	public static CSharpCodeFixTest<UnionJsonAnalyser, UnionJsonCodeFixProvider, DefaultVerifier> Fix(
		string source, string fixedSource, params DiagnosticResult[] diagnostics)
	{
		CSharpCodeFixTest<UnionJsonAnalyser, UnionJsonCodeFixProvider, DefaultVerifier> test = new()
		{
			TestCode = source,
			FixedCode = fixedSource,
		};
		Configure(test);
		test.ExpectedDiagnostics.AddRange(diagnostics);
		return test;
	}

	public static DiagnosticResult MissingConverter(int location, string name) =>
		new DiagnosticResult("URJ001", DiagnosticSeverity.Warning).WithLocation(location).WithArguments(name);

	public static DiagnosticResult MissingDiscriminator(int location, string name) =>
		new DiagnosticResult("URJ002", DiagnosticSeverity.Warning).WithLocation(location).WithArguments(name);

	public static DiagnosticResult UnsealedCase(int location, string name) =>
		new DiagnosticResult("URJ003", DiagnosticSeverity.Warning).WithLocation(location).WithArguments(name);

	private static void Configure(AnalyzerTest<DefaultVerifier> test)
	{
		test.ReferenceAssemblies = new ReferenceAssemblies("net11.0");
		test.TestState.AdditionalReferences.AddRange(_frameworkReferences);
		test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(typeof(UnionDiscriminatorAttribute).Assembly.Location));
		test.SolutionTransforms.Add((solution, projectId) =>
			solution.WithProjectParseOptions(projectId, new CSharpParseOptions(LanguageVersion.Preview)));
	}
}
