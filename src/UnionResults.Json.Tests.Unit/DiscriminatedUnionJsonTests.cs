using System.Text.Json;
using System.Text.Json.Serialization;
using UnionResults.Json;

namespace UnionResults.Json.Tests.Unit;

public sealed class DiscriminatedUnionJsonTests
{
	[Test]
	public async Task FirstCaseWithSharedPayloadShapeRoundTrips()
	{
		SameShapeCase original = new FirstShape("same");

		SameShapeCase copy = JsonSerializer.Deserialize<SameShapeCase>(JsonSerializer.Serialize(original));

		await Assert.That(copy is FirstShape { Value: "same" }).IsTrue();
	}

	[Test]
	public async Task SecondCaseWithSharedPayloadShapeRoundTrips()
	{
		SameShapeCase original = new SecondShape("same");

		SameShapeCase copy = JsonSerializer.Deserialize<SameShapeCase>(JsonSerializer.Serialize(original));

		await Assert.That(copy is SecondShape { Value: "same" }).IsTrue();
	}

	[Test]
	public async Task PopulatedCaseRoundTripsWhenNestedInAnotherUnion()
	{
		SameShapeCase inner = new FirstShape("nested");
		OuterCase original = inner;

		OuterCase copy = JsonSerializer.Deserialize<OuterCase>(JsonSerializer.Serialize(original));

		await Assert.That(copy is SameShapeCase shape && shape is FirstShape { Value: "nested" }).IsTrue();
	}

	[Test]
	public async Task ReadyRoundTripsDirectlyAndWhenNested()
	{
		EmptyCase original = new Ready();
		OuterCase outer = original;

		EmptyCase directCopy = JsonSerializer.Deserialize<EmptyCase>(JsonSerializer.Serialize(original));
		OuterCase nestedCopy = JsonSerializer.Deserialize<OuterCase>(JsonSerializer.Serialize(outer));

		using (Assert.Multiple())
		{
			await Assert.That(directCopy is Ready).IsTrue();
			await Assert.That(nestedCopy is EmptyCase status && status is Ready).IsTrue();
		}
	}

	[Test]
	public async Task PendingRoundTripsDirectlyAndWhenNested()
	{
		EmptyCase original = new Pending();
		OuterCase outer = original;

		EmptyCase directCopy = JsonSerializer.Deserialize<EmptyCase>(JsonSerializer.Serialize(original));
		OuterCase nestedCopy = JsonSerializer.Deserialize<OuterCase>(JsonSerializer.Serialize(outer));

		using (Assert.Multiple())
		{
			await Assert.That(directCopy is Pending).IsTrue();
			await Assert.That(nestedCopy is EmptyCase status && status is Pending).IsTrue();
		}
	}

	[Test]
	public void UnknownDiscriminatorIsRejected()
	{
		const string json = """{"type":"unexpected","value":{}}""";

		Assert.Throws(typeof(JsonException), () => _ = JsonSerializer.Deserialize<EmptyCase>(json));
	}

	[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
	public union OuterCase(SameShapeCase, EmptyCase);

	[UnionDiscriminator("shape")]
	[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
	public union SameShapeCase(FirstShape, SecondShape);

	[UnionDiscriminator("first-v1")]
	public sealed record FirstShape(string Value);

	[UnionDiscriminator("second-v1")]
	public sealed record SecondShape(string Value);

	[UnionDiscriminator("status")]
	[JsonConverter(typeof(DiscriminatedUnionJsonConverterFactory))]
	public union EmptyCase(Ready, Pending);

	[UnionDiscriminator("ready")]
	public sealed record Ready;

	[UnionDiscriminator("pending")]
	public sealed record Pending;
}
