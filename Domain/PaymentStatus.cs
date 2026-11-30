using System.Text.Json;
using System.Text.Json.Serialization;

namespace PesePay.Domain;

/// <summary>
/// Payment status returned from <see cref="IPesePayClient.CheckPaymentStatusAsync"/> and <see cref="IPesePayClient.PollPaymentAsync"/>.
/// </summary>
/// <param name="ReferenceNumber">The payment reference number.</param>
/// <param name="PollUrl">URL to poll for payment status updates.</param>
/// <param name="RedirectUrl">Optional redirect URL.</param>
/// <param name="InternalReference">PesePay's internal transaction reference.</param>
/// <param name="TransactionStatus">Raw transaction status from PesePay (e.g. "SUCCESS", "PENDING", "FAILED").</param>
/// <param name="TransactionStatusCode">Numeric status code.</param>
/// <param name="TransactionStatusDescription">Human-readable status description.</param>
/// <param name="TransactionMetadata">Method-specific values from PesePay, e.g. the InnBucks short code
/// and QR or the Omari SMS reference. Use <see cref="InnBucksCode"/>, <see cref="InnBucksQrCodePng"/>
/// and <see cref="OmariOtpReference"/> rather than reading keys directly.</param>
public record PaymentStatus(
    string ReferenceNumber,
    Uri PollUrl,
    Uri? RedirectUrl,
    string InternalReference,
    string TransactionStatus,
    int TransactionStatusCode,
    string TransactionStatusDescription,
    IReadOnlyDictionary<string, JsonElement>? TransactionMetadata = null)
{
    /// <summary>True if the payment was successful (<see cref="TransactionStatus"/> is "SUCCESS").</summary>
    public bool IsPaid => TransactionStatuses.IsPaid(TransactionStatus);

    /// <summary>
    /// Amounts and fees on the transaction. Compare <see cref="Domain.AmountDetails.Amount"/> and
    /// <see cref="Domain.AmountDetails.CurrencyCode"/> to your order before fulfilling.
    /// </summary>
    public AmountDetails? AmountDetails { get; init; }

    /// <summary>
    /// True once the status is final (paid or not): stop polling. See <see cref="TransactionStatuses"/>.
    /// </summary>
    public bool IsTerminal => TransactionStatuses.IsTerminal(TransactionStatus);

    /// <summary>
    /// Split payments only: the amount before the master merchant's share was added. Under an
    /// <c>ADD_ON</c> arrangement reconcile your order total against this, not
    /// <see cref="Domain.AmountDetails.Amount"/>. Null when the application has no split.
    /// </summary>
    [JsonIgnore]
    public decimal? SplitPrincipalAmount =>
        decimal.TryParse(Domain.TransactionMetadata.Text(TransactionMetadata, "splitPrincipalAmount"),
            System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v)
            ? v : null;


    /// <summary>
    /// InnBucks only: the short code the customer enters after dialling *569# (or in the
    /// InnBucks app) to approve the payment. InnBucks sends no prompt to the phone, so show this.
    /// </summary>
    [JsonIgnore]
    public string? InnBucksCode => Domain.TransactionMetadata.Text(TransactionMetadata, "code");

    /// <summary>
    /// InnBucks only: a base64-encoded PNG QR code the customer can scan with the InnBucks app.
    /// Render it as <c>data:image/png;base64,{value}</c>. Null if absent or not valid base64.
    /// </summary>
    [JsonIgnore]
    public string? InnBucksQrCodePng => Domain.TransactionMetadata.Base64Png(TransactionMetadata, "qrCode");

    /// <summary>
    /// Omari only: the reference quoted in the SMS that carries the customer's 6-digit code,
    /// so they can tell which code to enter. Submit the code with
    /// <see cref="IPesePayClient.ChargeOmariOtpAsync"/>.
    /// </summary>
    [JsonIgnore]
    public string? OmariOtpReference => Domain.TransactionMetadata.Text(TransactionMetadata, "otpReference");
}
