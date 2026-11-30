namespace PesePay.Domain;

/// <summary>
/// Request to initiate a redirect payment where the customer is sent to
/// a PesePay-hosted payment page to complete the transaction.
/// This is the only flow for cards (Visa, MasterCard, Zimswitch).
/// </summary>
/// <param name="Amount">The payment amount.</param>
/// <param name="Currency">Currency code (USD or ZiG).</param>
/// <param name="Reason">Reason for the payment.</param>
/// <param name="MerchantReference">Optional merchant reference, echoed back on the transaction.</param>
/// <param name="Method">Optional: opens the hosted page straight on this method instead of the picker.</param>
/// <param name="Metadata">Optional string key/value pairs carried on the transaction and returned as
/// <c>TransactionMetadata</c>. Required on an application with split payments, which must carry
/// <c>beneficiaryMerchantEmail</c>; see https://developers.pesepay.com/payments/split-payments/.</param>
public record RedirectPaymentRequest(
    decimal Amount,
    CurrencyCode Currency,
    string Reason,
    string? MerchantReference = null,
    PaymentMethodCode? Method = null,
    IReadOnlyDictionary<string, string>? Metadata = null);
