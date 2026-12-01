namespace PesePay.Domain;

/// <summary>
/// Request to initiate a seamless (server-to-server) payment for a wallet: EcoCash, InnBucks,
/// Omari or PayGo. Cards are not available this way; use
/// <see cref="IPesePayClient.InitiateRedirectPaymentAsync"/> with <see cref="RedirectPaymentRequest.Method"/>.
/// </summary>
/// <param name="Method">The payment method (e.g. EcoCash).</param>
/// <param name="Currency">Currency code (USD or ZiG).</param>
/// <param name="Amount">The payment amount.</param>
/// <param name="Reason">Reason for the payment.</param>
/// <param name="MerchantReference">Your merchant reference for this transaction (required).</param>
/// <param name="Email">Customer email.</param>
/// <param name="CustomerName">Optional customer name.</param>
/// <param name="PhoneNumber">Customer phone number. Required for EcoCash and Omari; InnBucks and PayGo need none.</param>
/// <param name="Card">Deprecated: PesePay has no seamless card payments.</param>
/// <param name="Metadata">Optional string key/value pairs carried on the transaction and returned as
/// <c>TransactionMetadata</c>. Required on an application with split payments, which must carry
/// <c>beneficiaryMerchantEmail</c>; see https://developers.pesepay.com/payments/split-payments/.</param>
public record SeamlessPaymentRequest(
    PaymentMethodCode Method,
    CurrencyCode Currency,
    decimal Amount,
    string Reason,
    string MerchantReference,
    string Email,
    string? CustomerName = null,
    string? PhoneNumber = null,
#pragma warning disable CS0618 // kept so existing callers still compile
    CardDetails? Card = null,
#pragma warning restore CS0618
    IReadOnlyDictionary<string, string>? Metadata = null);
