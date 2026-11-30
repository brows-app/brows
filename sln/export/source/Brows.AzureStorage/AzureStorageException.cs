using Azure;
using System.IO;
using System.Linq;

namespace Brows;

internal sealed class AzureStorageException : IOException {
    private AzureStorageException(string kind, string operation, int? status, string errorCode, string requestId)
        : base($"{operation}: {kind}") {
        Kind = kind;
        Operation = operation;
        Status = status;
        ErrorCode = errorCode;
        RequestId = requestId;
    }

    private static string SafeIdentifier(string value) {
        return
            value is { Length: > 0 and <= 128 } &&
            value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
                ? value
                : null;
    }

    internal string Kind { get; }
    internal string Operation { get; }
    internal int? Status { get; }
    internal string ErrorCode { get; }
    internal string RequestId { get; }

    internal static AzureStorageException From(Exception error, string operation) {
        var failure = error as RequestFailedException;
        var response = failure?.GetRawResponse();
        var code = failure?.ErrorCode;
        var requestId = default(string);
        if (response is not null) {
            if (code is null) {
                response.Headers.TryGetValue("x-ms-error-code", out code);
            }
            response.Headers.TryGetValue("x-ms-request-id", out requestId);
        }
        var kind = failure?.Status switch {
            401 or 403 => "Denied",
            404 => "NotFound",
            409 when code is "BlobArchived" or "BlobBeingRehydrated" => "Archived",
            429 or 503 => "Throttled",
            _ when error is InvalidDataException => "Malformed",
            _ => "Transport"
        };
        return new(kind, operation, failure?.Status, SafeIdentifier(code), SafeIdentifier(requestId));
    }
}
