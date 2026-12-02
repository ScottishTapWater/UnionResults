using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace UnionResults.Http;

/// <summary>Returns typed results for HTTP requests and JSON responses.</summary>
/// <remarks>Raw response methods return the original response for 2xx statuses and dispose other responses.</remarks>
public static class HttpClientExtensions
{
	/// <summary>Sends a GET and buffers the response content.</summary>
	/// <remarks>The caller owns a successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> GetResponse(
		this HttpClient client, Uri uri, CancellationToken cancellationToken = default)
	{
		return GetResponse(client, uri, HttpCompletionOption.ResponseContentRead, cancellationToken);
	}

	/// <summary>Sends a GET with the specified completion option.</summary>
	/// <remarks>The caller owns a successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> GetResponse(
		this HttpClient client, Uri uri, HttpCompletionOption completionOption, CancellationToken cancellationToken = default)
	{
		return ReadResponse(client.GetAsync(uri, completionOption, cancellationToken), cancellationToken);
	}

	/// <summary>Sends a POST and buffers the response content.</summary>
	/// <remarks>The caller owns the request content and any successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> PostResponse(
		this HttpClient client, Uri uri, HttpContent? content, CancellationToken cancellationToken = default)
	{
		return ReadResponse(client.PostAsync(uri, content, cancellationToken), cancellationToken);
	}

	/// <summary>Sends a PUT and buffers the response content.</summary>
	/// <remarks>The caller owns the request content and any successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> PutResponse(
		this HttpClient client, Uri uri, HttpContent? content, CancellationToken cancellationToken = default)
	{
		return ReadResponse(client.PutAsync(uri, content, cancellationToken), cancellationToken);
	}

	/// <summary>Sends a PATCH and buffers the response content.</summary>
	/// <remarks>The caller owns the request content and any successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> PatchResponse(
		this HttpClient client, Uri uri, HttpContent? content, CancellationToken cancellationToken = default)
	{
		return ReadResponse(client.PatchAsync(uri, content, cancellationToken), cancellationToken);
	}

	/// <summary>Sends a DELETE and buffers the response content.</summary>
	/// <remarks>The caller owns a successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> DeleteResponse(
		this HttpClient client, Uri uri, CancellationToken cancellationToken = default)
	{
		return ReadResponse(client.DeleteAsync(uri, cancellationToken), cancellationToken);
	}

	/// <summary>Sends an HTTP request and buffers the response content.</summary>
	/// <remarks>The caller owns the request and any successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> SendResponse(
		this HttpClient client, HttpRequestMessage request, CancellationToken cancellationToken = default)
	{
		return SendResponse(client, request, HttpCompletionOption.ResponseContentRead, cancellationToken);
	}

	/// <summary>Sends an HTTP request with the specified completion option.</summary>
	/// <remarks>The caller owns the request and any successful response. Caller cancellation propagates.</remarks>
	public static Task<Result<HttpResponseMessage, HttpError>> SendResponse(
		this HttpClient client, HttpRequestMessage request, HttpCompletionOption completionOption,
		CancellationToken cancellationToken = default)
	{
		return ReadResponse(client.SendAsync(request, completionOption, cancellationToken), cancellationToken);
	}

	/// <summary>Sends a GET and reads a non-null JSON response. Caller cancellation propagates.</summary>
	public static Task<Result<TResponse, HttpError>> GetJson<TResponse>(
		this HttpClient client, Uri uri, CancellationToken cancellationToken)
	{
		return ReadJsonResult<TResponse>(client.GetResponse(uri, cancellationToken), cancellationToken);
	}

	/// <summary>Posts a JSON value and reads a non-null JSON response. Caller cancellation propagates.</summary>
	public static Task<Result<TResponse, HttpError>> PostJson<TRequest, TResponse>(
		this HttpClient client, Uri uri, TRequest request, CancellationToken cancellationToken)
	{
		Task<Result<HttpResponseMessage, HttpError>> response =
			ReadResponse(client.PostAsJsonAsync(uri, request, cancellationToken), cancellationToken);
		return ReadJsonResult<TResponse>(response, cancellationToken);
	}

	private static async Task<Result<HttpResponseMessage, HttpError>> ReadResponse(
		Task<HttpResponseMessage> request, CancellationToken cancellationToken)
	{
		try
		{
			HttpResponseMessage response = await request;
			if (response.IsSuccessStatusCode)
			{
				return new Success<HttpResponseMessage>(response);
			}

			HttpStatusCode statusCode = response.StatusCode;
			response.Dispose();
			return new Failure<HttpError>(new HttpFailure(statusCode));
		}
		catch (HttpRequestException exception)
		{
			return MapRequestFailure(exception);
		}
		catch (OperationCanceledException exception) when (IsTimeout(exception, cancellationToken))
		{
			return new Failure<HttpError>(new TransportFailure(exception));
		}
	}

	private static async Task<Result<TResponse, HttpError>> ReadJsonResult<TResponse>(
		Task<Result<HttpResponseMessage, HttpError>> request, CancellationToken cancellationToken)
	{
		Result<HttpResponseMessage, HttpError> result = await request;
		if (result is Failure<HttpError> failure)
		{
			return failure;
		}

		if (result is not Success<HttpResponseMessage> success)
		{
			throw new InvalidOperationException("The HTTP result has no active case.");
		}

		try
		{
			using HttpResponseMessage response = success.Value;
			return await ReadJson<TResponse>(response, cancellationToken);
		}
		catch (HttpRequestException exception)
		{
			return MapRequestFailure(exception);
		}
		catch (OperationCanceledException exception) when (IsTimeout(exception, cancellationToken))
		{
			return new Failure<HttpError>(new TransportFailure(exception));
		}
	}

	private static Failure<HttpError> MapRequestFailure(HttpRequestException exception)
	{
		HttpError error = exception.StatusCode is HttpStatusCode code
			? new HttpFailure(code)
			: new TransportFailure(exception);
		return new Failure<HttpError>(error);
	}

	private static bool IsTimeout(OperationCanceledException exception, CancellationToken cancellationToken)
	{
		return !cancellationToken.IsCancellationRequested && exception.InnerException is TimeoutException;
	}

	private static async Task<Result<TResponse, HttpError>> ReadJson<TResponse>(
		HttpResponseMessage response, CancellationToken cancellationToken)
	{
		try
		{
			TResponse? value = await response.Content.ReadFromJsonAsync<TResponse>(cancellationToken);
			if (value is null)
			{
				JsonException cause = new("The response contained JSON null.");
				return new Failure<HttpError>(new InvalidResponse(response.StatusCode, cause));
			}

			return new Success<TResponse>(value);
		}
		catch (JsonException exception)
		{
			return new Failure<HttpError>(new InvalidResponse(response.StatusCode, exception));
		}
	}
}
