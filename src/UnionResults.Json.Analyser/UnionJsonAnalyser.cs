using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace UnionResults.Json.Analyser;

/// <summary>Checks native unions used with System.Text.Json for required attributes and sealed class cases.</summary>
/// <remarks>
/// Analyses statically known serializer types and public JSON properties, including nested collections
/// and union cases. It does not infer runtime options or values held as <c>object</c>.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnionJsonAnalyser : DiagnosticAnalyzer
{
	/// <summary>Identifies a serialized union missing the UnionResults JSON converter.</summary>
	public const string MissingConverterDiagnosticId = "URJ001";

	/// <summary>Identifies a case missing its stable JSON discriminator.</summary>
	public const string MissingDiscriminatorDiagnosticId = "URJ002";

	/// <summary>Identifies an unsealed class case whose derived instances are not supported by the converter.</summary>
	public const string UnsealedCaseDiagnosticId = "URJ003";

	private static readonly DiagnosticDescriptor _unsealedCaseRule = new(
		UnsealedCaseDiagnosticId,
		"Seal the union case",
		"Union case '{0}' must be sealed for the UnionResults JSON converter",
		"Serialization",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _missingConverterRule = new(
		MissingConverterDiagnosticId,
		"Add the union JSON converter",
		"Union '{0}' needs the UnionResults JSON converter",
		"Serialization",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	private static readonly DiagnosticDescriptor _missingDiscriminatorRule = new(
		MissingDiscriminatorDiagnosticId,
		"Add a union case discriminator",
		"Union case '{0}' needs a JSON discriminator",
		"Serialization",
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true);

	/// <inheritdoc/>
	public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
		[_missingConverterRule, _missingDiscriminatorRule, _unsealedCaseRule];

	/// <inheritdoc/>
	public override void Initialize(AnalysisContext context)
	{
		context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
		context.EnableConcurrentExecution();
		context.RegisterCompilationStartAction(start =>
		{
			INamedTypeSymbol? serializer = start.Compilation.GetTypeByMetadataName("System.Text.Json.JsonSerializer");
			INamedTypeSymbol? converterAttribute = start.Compilation.GetTypeByMetadataName("System.Text.Json.Serialization.JsonConverterAttribute");
			INamedTypeSymbol? converterFactory = start.Compilation.GetTypeByMetadataName(
				"UnionResults.Json.DiscriminatedUnionJsonConverterFactory");
			INamedTypeSymbol? discriminatorAttribute = start.Compilation.GetTypeByMetadataName(
				"UnionResults.Json.UnionDiscriminatorAttribute");
			INamedTypeSymbol? ignoreAttribute = start.Compilation.GetTypeByMetadataName(
				"System.Text.Json.Serialization.JsonIgnoreAttribute");
			INamedTypeSymbol? includeAttribute = start.Compilation.GetTypeByMetadataName(
				"System.Text.Json.Serialization.JsonIncludeAttribute");
			if (serializer is null || converterAttribute is null || discriminatorAttribute is null)
			{
				return;
			}

			CompilationState state = new(start.Compilation, serializer, converterAttribute, converterFactory,
				discriminatorAttribute, ignoreAttribute, includeAttribute);
			start.RegisterSymbolAction(state.CheckType, SymbolKind.NamedType);
		});
	}

	private sealed class CompilationState
	{
		private readonly Compilation _compilation;
		private readonly INamedTypeSymbol _serializer;
		private readonly INamedTypeSymbol _converterAttribute;
		private readonly INamedTypeSymbol? _converterFactory;
		private readonly INamedTypeSymbol _discriminatorAttribute;
		private readonly INamedTypeSymbol? _ignoreAttribute;
		private readonly INamedTypeSymbol? _includeAttribute;
		private readonly HashSet<INamedTypeSymbol> _serialized = new(SymbolEqualityComparer.Default);
		private readonly HashSet<INamedTypeSymbol> _missingCases = new(SymbolEqualityComparer.Default);
		private readonly HashSet<INamedTypeSymbol> _unsealedCases = new(SymbolEqualityComparer.Default);
		private readonly List<ITypeSymbol> _roots = [];
		private readonly Dictionary<INamedTypeSymbol, TypeReachability> _reachability = new(SymbolEqualityComparer.Default);
		private readonly object _scanLock = new();
		private bool _scanned;

		public CompilationState(Compilation compilation, INamedTypeSymbol serializer, INamedTypeSymbol converterAttribute,
			INamedTypeSymbol? converterFactory, INamedTypeSymbol discriminatorAttribute,
			INamedTypeSymbol? ignoreAttribute, INamedTypeSymbol? includeAttribute)
		{
			_compilation = compilation;
			_serializer = serializer;
			_converterAttribute = converterAttribute;
			_converterFactory = converterFactory;
			_discriminatorAttribute = discriminatorAttribute;
			_ignoreAttribute = ignoreAttribute;
			_includeAttribute = includeAttribute;
		}

		public void CheckType(SymbolAnalysisContext context)
		{
			if (context.Symbol is not INamedTypeSymbol type || type.DeclaringSyntaxReferences.Length == 0)
			{
				return;
			}
			EnsureScanned(context.CancellationToken);
			INamedTypeSymbol definition = type.OriginalDefinition;
			if (IsUnion(type) && _serialized.Contains(definition) && !HasOurConverter(type)
				&& GetIdentifierLocation(type, context.CancellationToken) is Location unionLocation)
			{
				context.ReportDiagnostic(Diagnostic.Create(_missingConverterRule, unionLocation, type.Name));
			}
			if (_missingCases.Contains(definition)
				&& GetIdentifierLocation(type, context.CancellationToken) is Location caseLocation)
			{
				context.ReportDiagnostic(Diagnostic.Create(_missingDiscriminatorRule, caseLocation, type.Name));
			}
			if (_unsealedCases.Contains(definition)
				&& GetIdentifierLocation(type, context.CancellationToken) is Location unsealedLocation)
			{
				context.ReportDiagnostic(Diagnostic.Create(_unsealedCaseRule, unsealedLocation, type.Name));
			}
		}

		private void EnsureScanned(System.Threading.CancellationToken cancellationToken)
		{
			lock (_scanLock)
			{
				if (_scanned)
				{
					return;
				}

				HashSet<INamedTypeSymbol> configured = new(SymbolEqualityComparer.Default);
				foreach (SyntaxTree tree in _compilation.SyntaxTrees)
				{
					SemanticModel model = _compilation.GetSemanticModel(tree);
					foreach (SyntaxNode node in tree.GetRoot(cancellationToken).DescendantNodes())
					{
						if (node is InvocationExpressionSyntax invocation)
						{
							CheckSerializerCall(invocation, model, cancellationToken);
						}
						else if (node is TypeDeclarationSyntax declaration
							&& model.GetDeclaredSymbol(declaration, cancellationToken) is INamedTypeSymbol type
							&& IsUnion(type) && HasOurConverter(type))
						{
							configured.Add(type.OriginalDefinition);
						}
					}
				}
				AnalyseRoots(cancellationToken);
				configured.UnionWith(_serialized);
				foreach (INamedTypeSymbol union in configured)
				{
					foreach (INamedTypeSymbol caseType in GetCaseTypes(union))
					{
						if (caseType.TypeKind == TypeKind.Class && !caseType.IsSealed)
						{
							_unsealedCases.Add(caseType.OriginalDefinition);
						}
						if (!HasAttribute(caseType, _discriminatorAttribute))
						{
							_missingCases.Add(caseType.OriginalDefinition);
						}
					}
				}
				_scanned = true;
			}
		}

		private void CheckSerializerCall(InvocationExpressionSyntax invocation, SemanticModel model,
			System.Threading.CancellationToken cancellationToken)
		{
			if (model.GetSymbolInfo(invocation, cancellationToken).Symbol is not IMethodSymbol method
				|| !SymbolEqualityComparer.Default.Equals(method.ContainingType, _serializer)
				|| !IsSerializationMethod(method.Name))
			{
				return;
			}

			foreach (ITypeSymbol type in method.TypeArguments)
			{
				_roots.Add(type);
			}

			foreach (ArgumentSyntax argument in invocation.ArgumentList.Arguments)
			{
				if (argument.Expression is TypeOfExpressionSyntax typeOf
					&& model.GetTypeInfo(typeOf.Type, cancellationToken).Type is ITypeSymbol type)
				{
					_roots.Add(type);
				}
			}

			if (!method.IsGenericMethod && method.Name.StartsWith("Serialize")
				&& invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression is ExpressionSyntax valueExpression
				&& model.GetTypeInfo(valueExpression, cancellationToken).Type is ITypeSymbol valueType)
			{
				_roots.Add(valueType);
			}
		}

		private void AnalyseRoots(CancellationToken cancellationToken)
		{
			Queue<ITypeSymbol> pending = new(_roots);
			while (pending.Count > 0)
			{
				cancellationToken.ThrowIfCancellationRequested();
				Discover(pending.Dequeue(), pending);
			}

			// Generic substitutions can keep changing constructed types while their parameter flow stays finite.
			bool changed;
			do
			{
				changed = false;
				foreach (KeyValuePair<INamedTypeSymbol, TypeReachability> entry in _reachability)
				{
					cancellationToken.ThrowIfCancellationRequested();
					TypeReachability next = new();
					if (IsUnion(entry.Key))
					{
						next.Unions.Add(entry.Key);
					}
					foreach (ITypeSymbol memberType in GetSerializableMemberTypes(entry.Key))
					{
						Evaluate(memberType, next);
					}
					int previousUnionCount = entry.Value.Unions.Count;
					int previousParameterCount = entry.Value.Parameters.Count;
					entry.Value.Unions.UnionWith(next.Unions);
					entry.Value.Parameters.UnionWith(next.Parameters);
					changed |= entry.Value.Unions.Count != previousUnionCount
						|| entry.Value.Parameters.Count != previousParameterCount;
				}
			}
			while (changed);

			foreach (ITypeSymbol root in _roots)
			{
				cancellationToken.ThrowIfCancellationRequested();
				TypeReachability result = new();
				Evaluate(root, result);
				_serialized.UnionWith(result.Unions);
			}
		}

		private void Discover(ITypeSymbol type, Queue<ITypeSymbol> pending)
		{
			if (type is IArrayTypeSymbol array)
			{
				pending.Enqueue(array.ElementType);
				return;
			}
			if (type is not INamedTypeSymbol named || type.SpecialType == SpecialType.System_String)
			{
				return;
			}
			foreach (INamedTypeSymbol part in ContainingTypes(named))
			{
				foreach (ITypeSymbol argument in part.TypeArguments)
				{
					pending.Enqueue(argument);
				}
			}
			INamedTypeSymbol definition = named.OriginalDefinition;
			if (_reachability.ContainsKey(definition))
			{
				return;
			}
			_reachability.Add(definition, new TypeReachability());
			foreach (ITypeSymbol memberType in GetSerializableMemberTypes(definition))
			{
				pending.Enqueue(memberType);
			}
		}

		private void Evaluate(ITypeSymbol type, TypeReachability result)
		{
			if (type is ITypeParameterSymbol parameter)
			{
				result.Parameters.Add(parameter.OriginalDefinition);
				return;
			}
			if (type is IArrayTypeSymbol array)
			{
				Evaluate(array.ElementType, result);
				return;
			}
			if (type is not INamedTypeSymbol named || type.SpecialType == SpecialType.System_String)
			{
				return;
			}
			if (!_reachability.TryGetValue(named.OriginalDefinition, out TypeReachability? summary))
			{
				return;
			}
			result.Unions.UnionWith(summary.Unions);
			foreach (INamedTypeSymbol part in ContainingTypes(named))
			{
				for (int index = 0; index < part.TypeParameters.Length; index++)
				{
					if (summary.Parameters.Contains(part.TypeParameters[index].OriginalDefinition))
					{
						Evaluate(part.TypeArguments[index], result);
					}
				}
			}
		}

		private IEnumerable<ITypeSymbol> GetSerializableMemberTypes(INamedTypeSymbol definition)
		{
			if (HasOtherConverter(definition))
			{
				return [];
			}
			if (IsUnion(definition))
			{
				return GetCaseTypes(definition);
			}
			INamedTypeSymbol? enumerable = definition.AllInterfaces.Prepend(definition).FirstOrDefault(candidate =>
				candidate.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);
			if (enumerable is not null)
			{
				return [enumerable.TypeArguments[0]];
			}
			return GetInheritedSerializableMemberTypes(definition);
		}

		private IEnumerable<ITypeSymbol> GetInheritedSerializableMemberTypes(INamedTypeSymbol type)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.BaseType)
			{
				foreach (IPropertySymbol property in current.GetMembers().OfType<IPropertySymbol>().Where(IsSerializableProperty))
				{
					yield return property.Type;
				}
				foreach (IFieldSymbol field in current.GetMembers().OfType<IFieldSymbol>().Where(IsSerializableField))
				{
					yield return field.Type;
				}
			}
		}

		private static IEnumerable<INamedTypeSymbol> ContainingTypes(INamedTypeSymbol type)
		{
			for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
			{
				yield return current;
			}
		}

		private sealed class TypeReachability
		{
			public HashSet<ITypeParameterSymbol> Parameters { get; } = new(SymbolEqualityComparer.Default);
			public HashSet<INamedTypeSymbol> Unions { get; } = new(SymbolEqualityComparer.Default);
		}

		// Roslyn marks C# 15 union symbols as experimental in 5.9.0.
#pragma warning disable RSEXPERIMENTAL006
		private bool IsUnion(INamedTypeSymbol type) => type.IsUnion;
#pragma warning restore RSEXPERIMENTAL006

		private bool HasOurConverter(INamedTypeSymbol type) => type.GetAttributes().Any(attribute =>
			IsConverterAttribute(attribute) && IsOurConverter(attribute));

		private bool HasOtherConverter(ISymbol symbol) => symbol.GetAttributes().Any(attribute =>
			IsConverterAttribute(attribute) && !IsOurConverter(attribute));

		private bool IsConverterAttribute(AttributeData attribute)
		{
			for (INamedTypeSymbol? type = attribute.AttributeClass; type is not null; type = type.BaseType)
			{
				if (SymbolEqualityComparer.Default.Equals(type, _converterAttribute))
				{
					return true;
				}
			}
			return false;
		}

		private bool IsOurConverter(AttributeData attribute) =>
			attribute.ConstructorArguments.Length == 1
			&& attribute.ConstructorArguments[0].Value is INamedTypeSymbol factory
			&& _converterFactory is not null
			&& SymbolEqualityComparer.Default.Equals(factory, _converterFactory);

		private static bool HasAttribute(ISymbol symbol, INamedTypeSymbol attributeType) =>
			symbol.GetAttributes().Any(attribute => SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, attributeType));

		private bool IsSerializableProperty(IPropertySymbol property) =>
			!property.IsStatic && !property.IsIndexer && !IsAlwaysIgnored(property) && !HasOtherConverter(property)
			&& ((property.DeclaredAccessibility == Accessibility.Public
				&& property.GetMethod?.DeclaredAccessibility == Accessibility.Public)
				|| (_includeAttribute is not null && HasAttribute(property, _includeAttribute)));

		private bool IsSerializableField(IFieldSymbol field) =>
			!field.IsStatic && _includeAttribute is not null && HasAttribute(field, _includeAttribute)
			&& !IsAlwaysIgnored(field) && !HasOtherConverter(field);

		private bool IsAlwaysIgnored(ISymbol symbol)
		{
			AttributeData? ignore = symbol.GetAttributes().FirstOrDefault(attribute =>
				SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, _ignoreAttribute));
			if (ignore is null)
			{
				return false;
			}

			KeyValuePair<string, TypedConstant> condition = ignore.NamedArguments.FirstOrDefault(argument =>
				argument.Key == "Condition");
			return condition.Key is null || condition.Value.Value is null || (int)condition.Value.Value == 1;
		}

		private static IEnumerable<INamedTypeSymbol> GetCaseTypes(INamedTypeSymbol union) =>
			union.InstanceConstructors.Where(constructor => constructor.DeclaredAccessibility == Accessibility.Public
				&& constructor.Parameters.Length == 1)
				.Select(constructor => constructor.Parameters[0].Type)
				.OfType<INamedTypeSymbol>();

		private static Location? GetIdentifierLocation(INamedTypeSymbol type, System.Threading.CancellationToken cancellationToken)
		{
			foreach (SyntaxReference reference in type.DeclaringSyntaxReferences)
			{
				if (reference.GetSyntax(cancellationToken) is TypeDeclarationSyntax declaration)
				{
					return declaration.Identifier.GetLocation();
				}
			}
			return null;
		}

		private static bool IsSerializationMethod(string name) =>
			name.StartsWith("Serialize") || name.StartsWith("Deserialize");
	}
}
