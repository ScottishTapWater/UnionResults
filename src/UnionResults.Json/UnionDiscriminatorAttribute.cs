namespace UnionResults.Json;

/// <summary>Assigns a stable JSON discriminator to a native C# union case.</summary>
/// <remarks>
/// Apply this attribute to each case class or struct of a union configured with
/// <see cref="DiscriminatedUnionJsonConverterFactory"/>. Use a distinct, stable value for each case;
/// changing it changes the JSON contract.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class UnionDiscriminatorAttribute : Attribute
{
	/// <summary>Creates a discriminator for a union case.</summary>
	/// <param name="value">The non-empty value written to the JSON <c>type</c> property.</param>
	/// <exception cref="ArgumentException">The value is empty or whitespace.</exception>
	public UnionDiscriminatorAttribute(string value)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(value);
		Value = value;
	}

	/// <summary>Gets the case's wire-format discriminator.</summary>
	public string Value { get; }
}
