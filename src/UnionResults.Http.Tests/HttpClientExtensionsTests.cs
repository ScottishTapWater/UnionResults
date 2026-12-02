using System.Net;
using System.Net.Http.Json;
using System.Text;

namespace UnionResults.Http.Tests;

internal sealed class HttpClientExtensionsTests
{
	private static readonly Uri _endpoint = new("https://example.test/items");

	[Test]
	[Arguments("GET")]
	[Arguments("POST")]
	[Arguments("PUT")]
	[Arguments("PATCH")]
	[Arguments("DELETE")]
	public async Task VerbHelpersForwardTheMethodUriAndContent(string method)
	{
		using StringContent suppliedContent = new("request body");
		HttpContent? expectedContent = method is "GET" or "DELETE" ? null : suppliedContent;
		using HttpClient client = new(new StubHandler(async (request, cancellationToken) =>
		{
			await Assert.That(request.Method.Method).IsEqualTo(method);
			await Assert.That(request.RequestUri).IsEqualTo(_endpoint);
			await Assert.That(request.Content).IsSameReferenceAs(expectedContent);
			return new HttpResponseMessage(HttpStatusCode.NoContent);
		}));

		Result<HttpResponseMessage, HttpError> result = await (method switch
		{
			"GET" => client.GetResponse(_endpoint),
			"POST" => client.PostResponse(_endpoint, expectedContent),
			"PUT" => client.PutResponse(_endpoint, expectedContent),
			"PATCH" => client.PatchResponse(_endpoint, expectedContent),
			"DELETE" => client.DeleteResponse(_endpoint),
			_ => throw new ArgumentOutOfRangeException(nameof(method))
		});

		using HttpResponseMessage response = SuccessfulResponse(result);
		await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NoContent);
		await Assert.That(await suppliedContent.ReadAsStringAsync()).IsEqualTo("request body");
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task DefaultCompletionBuffersContent(bool sendRequest)
	{
		TrackingContent content = new();
		using HttpRequestMessage request = new(HttpMethod.Get, _endpoint);
		using HttpClient client = new(new StubHandler((_, _) => Task.FromResult(
			new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));

		Result<HttpResponseMessage, HttpError> result = sendRequest
			? await client.SendResponse(request)
			: await client.GetResponse(_endpoint);

		using HttpResponseMessage response = SuccessfulResponse(result);
		await Assert.That(content.WasSerialised).IsTrue();
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task HeadersOnlyCompletionTransfersTheUnbufferedResponse(bool sendRequest)
	{
		Uri finalUri = new("https://example.test/final");
		TrackingContent content = new();
		HttpResponseMessage returnedResponse = new(HttpStatusCode.Accepted) { Content = content };
		using HttpRequestMessage request = new(HttpMethod.Get, _endpoint);
		using HttpClient client = new(new StubHandler((sentRequest, _) =>
		{
			sentRequest.RequestUri = finalUri;
			returnedResponse.RequestMessage = sentRequest;
			returnedResponse.Headers.Location = new Uri("/next", UriKind.Relative);
			return Task.FromResult(returnedResponse);
		}));

		Result<HttpResponseMessage, HttpError> result = sendRequest
			? await client.SendResponse(request, HttpCompletionOption.ResponseHeadersRead)
			: await client.GetResponse(_endpoint, HttpCompletionOption.ResponseHeadersRead);

		using (HttpResponseMessage response = SuccessfulResponse(result))
		{
			await Assert.That(response).IsSameReferenceAs(returnedResponse);
			await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.Accepted);
			await Assert.That(response.RequestMessage?.RequestUri).IsEqualTo(finalUri);
			await Assert.That(response.Headers.Location?.OriginalString).IsEqualTo("/next");
			await Assert.That(content.WasSerialised).IsFalse();
			await Assert.That(content.WasDisposed).IsFalse();
			await Assert.That(await response.Content.ReadAsStringAsync()).IsEqualTo("response body");
		}

		await Assert.That(content.WasDisposed).IsTrue();
	}

	[Test]
	[Arguments(HttpStatusCode.OK)]
	[Arguments(HttpStatusCode.TemporaryRedirect)]
	[Arguments(HttpStatusCode.BadRequest)]
	public async Task SendLeavesRequestOwnershipWithTheCaller(HttpStatusCode statusCode)
	{
		TrackingContent requestContent = new();
		TrackingContent responseContent = new();
		using (HttpRequestMessage request = new(HttpMethod.Options, _endpoint) { Content = requestContent })
		{
			request.Headers.Add("X-Test", "preserved");
			using HttpClient client = new(new StubHandler(async (sentRequest, _) =>
			{
				await Assert.That(sentRequest).IsSameReferenceAs(request);
				await Assert.That(sentRequest.Headers.GetValues("X-Test").Single()).IsEqualTo("preserved");
				return new HttpResponseMessage(statusCode) { Content = responseContent };
			}));

			Result<HttpResponseMessage, HttpError> result = await client.SendResponse(
				request, HttpCompletionOption.ResponseHeadersRead);

			await Assert.That(requestContent.WasDisposed).IsFalse();
			if (statusCode == HttpStatusCode.OK)
			{
				using HttpResponseMessage response = SuccessfulResponse(result);
				await Assert.That(responseContent.WasDisposed).IsFalse();
			}
			else
			{
				await Assert.That(result is Failure<HttpError> { Error: HttpFailure failure } &&
					failure.Code == statusCode).IsTrue();
				await Assert.That(responseContent.WasDisposed).IsTrue();
				await Assert.That(responseContent.WasSerialised).IsFalse();
			}
		}

		await Assert.That(requestContent.WasDisposed).IsTrue();
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task RawRequestMapsHttpRequestExceptions(bool hasStatusCode)
	{
		HttpStatusCode? statusCode = hasStatusCode ? HttpStatusCode.ServiceUnavailable : null;
		HttpRequestException cause = new("Request failed.", null, statusCode);
		using HttpClient client = new(new StubHandler((_, _) => throw cause));

		Result<HttpResponseMessage, HttpError> result = await client.GetResponse(_endpoint);

		bool mapped = statusCode is HttpStatusCode code
			? result is Failure<HttpError> { Error: HttpFailure httpFailure } && httpFailure.Code == code
			: result is Failure<HttpError> { Error: TransportFailure transportFailure } && transportFailure.Cause == cause;
		await Assert.That(mapped).IsTrue();
	}

	[Test]
	public async Task RawRequestMapsTimeouts()
	{
		TaskCanceledException timeout = new("Request timed out.", new TimeoutException());
		using HttpClient client = new(new StubHandler((_, _) => throw timeout));

		Result<HttpResponseMessage, HttpError> result = await client.GetResponse(_endpoint);

		await Assert.That(result is Failure<HttpError> { Error: TransportFailure { Cause.InnerException: TimeoutException } })
			.IsTrue();
	}

	[Test]
	public async Task RawRequestPropagatesCallerCancellation()
	{
		using CancellationTokenSource cancellation = new();
		using HttpClient client = new(new StubHandler((_, cancellationToken) =>
		{
			cancellation.Cancel();
			cancellationToken.ThrowIfCancellationRequested();
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
		}));

		await Assert.That(() => client.GetResponse(_endpoint, cancellation.Token)).Throws<OperationCanceledException>();
	}

	[Test]
	public async Task GetReadsTheJsonResponse()
	{
		using HttpClient client = new(new StubHandler(async (request, _) =>
		{
			await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
			await Assert.That(request.RequestUri).IsEqualTo(_endpoint);
			return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(42) };
		}));

		Result<int, HttpError> result = await client.GetJson<int>(_endpoint, CancellationToken.None);

		await Assert.That(result is Success<int> { Value: 42 }).IsTrue();
	}

	[Test]
	public async Task PostSendsJsonAndReadsADifferentResponseType()
	{
		using HttpClient client = new(new StubHandler(async (request, cancellationToken) =>
		{
			await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
			await Assert.That(request.RequestUri).IsEqualTo(_endpoint);
			HttpContent content = request.Content ?? throw new InvalidOperationException("Missing request body.");
			await Assert.That(content.Headers.ContentType?.MediaType).IsEqualTo("application/json");
			await Assert.That(await content.ReadFromJsonAsync<int>(cancellationToken)).IsEqualTo(42);
			return new HttpResponseMessage(HttpStatusCode.Created) { Content = JsonContent.Create("accepted") };
		}));

		Result<string, HttpError> result = await client.PostJson<int, string>(_endpoint, 42, CancellationToken.None);

		await Assert.That(result is Success<string> { Value: "accepted" }).IsTrue();
	}

	[Test]
	public async Task UnsuccessfulStatusTakesPrecedenceOverAnInvalidBody()
	{
		using HttpClient client = new(new StubHandler((_, _) => Task.FromResult(
			new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("not JSON") })));

		Result<string, HttpError> result = await client.GetJson<string>(_endpoint, CancellationToken.None);

		await Assert.That(result is Failure<HttpError> { Error: HttpFailure { Code: HttpStatusCode.NotFound } }).IsTrue();
	}

	[Test]
	[Arguments("not JSON")]
	[Arguments("")]
	[Arguments("null")]
	public async Task InvalidResponsePreservesTheSuccessfulStatus(string body)
	{
		using HttpClient client = new(new StubHandler((_, _) => Task.FromResult(
			new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(body) })));

		Result<string, HttpError> result = await client.PostJson<int, string>(_endpoint, 42, CancellationToken.None);

		await Assert.That(result is Failure<HttpError> { Error: InvalidResponse { Code: HttpStatusCode.Created } }).IsTrue();
	}

	[Test]
	public async Task TransportFailurePreservesTheCause()
	{
		HttpRequestException cause = new(HttpRequestError.NameResolutionError);
		using HttpClient client = new(new StubHandler((_, _) => throw cause));

		Result<int, HttpError> result = await client.GetJson<int>(_endpoint, CancellationToken.None);

		await Assert.That(result is Failure<HttpError> { Error: TransportFailure failure } && failure.Cause == cause).IsTrue();
	}

	[Test]
	public async Task TimeoutReturnsATransportFailure()
	{
		TaskCanceledException timeout = new("Request timed out.", new TimeoutException());
		using HttpClient client = new(new StubHandler((_, _) => throw timeout));

		Result<int, HttpError> result = await client.GetJson<int>(_endpoint, CancellationToken.None);

		await Assert.That(result is Failure<HttpError> { Error: TransportFailure { Cause.InnerException: TimeoutException } }).IsTrue();
	}

	[Test]
	public async Task CallerCancellationPropagates()
	{
		using CancellationTokenSource cancellation = new();
		using HttpClient client = new(new StubHandler((_, cancellationToken) =>
		{
			cancellation.Cancel();
			cancellationToken.ThrowIfCancellationRequested();
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
		}));

		await Assert.That(() => client.GetJson<int>(_endpoint, cancellation.Token)).Throws<OperationCanceledException>();
	}

	private static HttpResponseMessage SuccessfulResponse(Result<HttpResponseMessage, HttpError> result)
	{
		if (result is Success<HttpResponseMessage> success)
		{
			return success.Value;
		}

		throw new InvalidOperationException("Expected a successful HTTP response.");
	}

	private sealed class TrackingContent : HttpContent
	{
		private static readonly byte[] _responseBody = Encoding.UTF8.GetBytes("response body");

		public bool WasSerialised { get; private set; }

		public bool WasDisposed { get; private set; }

		protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
		{
			WasSerialised = true;
			return stream.WriteAsync(_responseBody).AsTask();
		}

		protected override bool TryComputeLength(out long length)
		{
			length = _responseBody.Length;
			return true;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				WasDisposed = true;
			}

			base.Dispose(disposing);
		}
	}

	private sealed class StubHandler : HttpMessageHandler
	{
		private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

		public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
		{
			_respond = respond;
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			return _respond(request, cancellationToken);
		}
	}
}
