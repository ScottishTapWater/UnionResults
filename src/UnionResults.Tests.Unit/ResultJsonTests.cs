using System.Text.Json;

namespace UnionResults.Tests.Unit;

public sealed class ResultJsonTests
{
	[Test]
	public async Task SuccessAndFailureRoundTripWithoutSerializerOptions()
	{
		Result<string, string> success = new Success<string>("ready");
		Result<string, string> failure = new Failure<string>("ready");

		string successJson = JsonSerializer.Serialize(success);
		string failureJson = JsonSerializer.Serialize(failure);

		using (Assert.Multiple())
		{
			await Assert.That(successJson).IsEqualTo("""{"type":"success","value":{"Value":"ready"}}""");
			await Assert.That(failureJson).IsEqualTo("""{"type":"failure","value":{"Error":"ready"}}""");
			await Assert.That(JsonSerializer.Deserialize<Result<string, string>>(successJson)
				is Success<string> { Value: "ready" }).IsTrue();
			await Assert.That(JsonSerializer.Deserialize<Result<string, string>>(failureJson)
				is Failure<string> { Error: "ready" }).IsTrue();
		}
	}
}
