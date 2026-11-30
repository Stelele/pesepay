using System.Text.Json;

namespace PesePay.Domain;

/// <summary>
/// The body PesePay POSTs to your <c>resultUrl</c>, once, when a transaction reaches a final
/// status. It is plain JSON (not encrypted) and unsigned, so treat it as a signal and confirm
/// with <see cref="IPesePayClient.VerifyCallbackAsync"/> before fulfilling.
/// See https://developers.pesepay.com/webhooks/result-callback/.
/// </summary>
public record PesePayCallback(
    string ReferenceNumber,
    string? TransactionStatus,
    int? TransactionStatusCode = null,
    string? TransactionStatusDescription = null,
    AmountDetails? AmountDetails = null,
    string? ReasonForPayment = null,
    string? DateOfTransaction = null,
    long? ApplicationId = null,
    string? ApplicationName = null,
    Uri? PollUrl = null,
    IReadOnlyDictionary<string, JsonElement>? TransactionMetadata = null)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>
    /// Reads a callback body. Throws <see cref="PesePayException"/> if it isn't a PesePay result
    /// (not JSON, or no reference number).
    /// </summary>
    public static PesePayCallback Parse(string body)
    {
        PesePayCallback? callback;
        try
        {
            callback = JsonSerializer.Deserialize<PesePayCallback>(body, Options);
        }
        catch (JsonException ex)
        {
            throw new PesePayException("The callback body is not valid JSON.", ex);
        }

        if (string.IsNullOrWhiteSpace(callback?.ReferenceNumber))
            throw new PesePayException("The callback body has no referenceNumber.");
        return callback;
    }
}
