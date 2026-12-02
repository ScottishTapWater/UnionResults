using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Simplification;

namespace UnionResults.Json.Analyser;

/// <summary>Adds required JSON attributes or seals a union case for UnionResults.Json.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UnionJsonCodeFixProvider))]
[Shared]
public sealed class UnionJsonCodeFixProvider : CodeFixProvider
{
	/// <inheritdoc/>
	public override ImmutableArray<string> FixableDiagnosticIds =>
		[UnionJsonAnalyser.MissingConverterDiagnosticId, UnionJsonAnalyser.MissingDiscriminatorDiagnosticId,
			UnionJsonAnalyser.UnsealedCaseDiagnosticId];

	/// <inheritdoc/>
	public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

	/// <inheritdoc/>
	public override async Task RegisterCodeFixesAsync(CodeFixContext context)
	{
		SyntaxNode? root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
		if (root is null)
		{
			return;
		}

		foreach (Diagnostic diagnostic in context.Diagnostics)
		{
			TypeDeclarationSyntax? declaration = root.FindNode(diagnostic.Location.SourceSpan)
				.FirstAncestorOrSelf<TypeDeclarationSyntax>();
			if (declaration is null)
			{
				continue;
			}
			if (diagnostic.Id == UnionJsonAnalyser.UnsealedCaseDiagnosticId)
			{
				SemanticModel? model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
				if (model?.GetDeclaredSymbol(declaration, context.CancellationToken) is INamedTypeSymbol caseType
					&& await CanSealCase(caseType, context.Document.Project.Solution, context.CancellationToken).ConfigureAwait(false))
				{
					context.RegisterCodeFix(CodeAction.Create("Seal union case",
						cancellationToken => SealCase(context.Document, declaration, cancellationToken),
						equivalenceKey: diagnostic.Id), diagnostic);
				}
				continue;
			}

			string title = diagnostic.Id == UnionJsonAnalyser.MissingConverterDiagnosticId
				? "Add union JSON converter"
				: "Add union case discriminator";
			context.RegisterCodeFix(CodeAction.Create(title,
				cancellationToken => AddAttribute(context.Document, declaration, diagnostic.Id, cancellationToken),
				equivalenceKey: diagnostic.Id), diagnostic);
		}
	}

	private static async Task<bool> CanSealCase(INamedTypeSymbol caseType, Solution solution,
		CancellationToken cancellationToken)
	{
		if (caseType.IsAbstract || caseType.GetMembers().Any(member =>
			!member.IsImplicitlyDeclared && member.IsVirtual && !member.IsOverride))
		{
			return false;
		}

		return !(await SymbolFinder.FindDerivedClassesAsync(caseType, solution, cancellationToken: cancellationToken)
			.ConfigureAwait(false)).Any();
	}

	private static async Task<Document> SealCase(Document document, TypeDeclarationSyntax declaration,
		CancellationToken cancellationToken)
	{
		SyntaxNode root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
		SyntaxTokenList modifiers = declaration.Modifiers;
		int position = modifiers.IndexOf(SyntaxKind.PartialKeyword);
		if (position < 0)
		{
			position = modifiers.Count;
		}
		TypeDeclarationSyntax replacement = declaration.WithModifiers(
			modifiers.Insert(position, SyntaxFactory.Token(SyntaxKind.SealedKeyword)))
			.WithAdditionalAnnotations(Formatter.Annotation);
		return document.WithSyntaxRoot(root.ReplaceNode(declaration, replacement));
	}

	private static async Task<Solution> AddAttribute(Document document, TypeDeclarationSyntax declaration,
		string diagnosticId, CancellationToken cancellationToken)
	{
		SyntaxNode root = (await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
		Solution solution = document.Project.Solution;
		AttributeSyntax attribute = diagnosticId == UnionJsonAnalyser.MissingConverterDiagnosticId
			? CreateConverterAttribute()
			: CreateDiscriminatorAttribute(declaration.Identifier.ValueText);
		if (diagnosticId == UnionJsonAnalyser.MissingConverterDiagnosticId)
		{
			SemanticModel? model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
			INamedTypeSymbol? type = model?.GetDeclaredSymbol(declaration, cancellationToken);
			AttributeData? existing = type?.GetAttributes().FirstOrDefault(candidate =>
				candidate.AttributeClass?.ToDisplayString() == "System.Text.Json.Serialization.JsonConverterAttribute");
			if (existing?.ApplicationSyntaxReference is SyntaxReference reference
				&& reference.GetSyntax(cancellationToken) is AttributeSyntax existingSyntax
				&& solution.GetDocument(reference.SyntaxTree) is Document existingDocument)
			{
				SyntaxNode existingRoot = (await existingDocument.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false))!;
				return solution.WithDocumentSyntaxRoot(existingDocument.Id, existingRoot.ReplaceNode(existingSyntax,
					attribute.WithTriviaFrom(existingSyntax).WithAdditionalAnnotations(Formatter.Annotation)));
			}
		}
		AttributeListSyntax list = SyntaxFactory.AttributeList(SyntaxFactory.SingletonSeparatedList(attribute))
			.WithLeadingTrivia(declaration.GetLeadingTrivia())
			.WithTrailingTrivia(SyntaxFactory.EndOfLine("\n"));
		TypeDeclarationSyntax replacement = declaration.WithLeadingTrivia(SyntaxTriviaList.Empty).AddAttributeLists(list)
			.WithAdditionalAnnotations(Formatter.Annotation);
		return solution.WithDocumentSyntaxRoot(document.Id, root.ReplaceNode(declaration, replacement));
	}

	private static AttributeSyntax CreateConverterAttribute()
	{
		return SyntaxFactory.Attribute(SyntaxFactory.ParseName("global::System.Text.Json.Serialization.JsonConverter")
			.WithAdditionalAnnotations(Simplifier.Annotation),
			SyntaxFactory.AttributeArgumentList(SyntaxFactory.SingletonSeparatedList(
				SyntaxFactory.AttributeArgument(SyntaxFactory.TypeOfExpression(
					SyntaxFactory.ParseTypeName("global::UnionResults.Json.DiscriminatedUnionJsonConverterFactory")
						.WithAdditionalAnnotations(Simplifier.Annotation))))));
	}

	private static AttributeSyntax CreateDiscriminatorAttribute(string caseName)
	{
		return SyntaxFactory.Attribute(SyntaxFactory.ParseName("global::UnionResults.Json.UnionDiscriminator")
			.WithAdditionalAnnotations(Simplifier.Annotation),
			SyntaxFactory.AttributeArgumentList(SyntaxFactory.SingletonSeparatedList(
				SyntaxFactory.AttributeArgument(SyntaxFactory.LiteralExpression(
					SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(caseName))))));
	}

}
