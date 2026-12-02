namespace UnionResults.Http;

/// <summary>An unsuccessful HTTP status, a transport failure, or an unreadable JSON response.</summary>
public union HttpError(HttpFailure, TransportFailure, InvalidResponse);
