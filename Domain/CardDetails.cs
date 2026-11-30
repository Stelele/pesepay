namespace PesePay.Domain;

/// <summary>Deprecated: card details for the seamless flow, which PesePay does not offer for cards.</summary>
[Obsolete("PesePay has no seamless card payments: cards are entered on the hosted page. Use " +
    "InitiateRedirectPaymentAsync with RedirectPaymentRequest.Method = Visa, MasterCard or Zimswitch. " +
    "See https://developers.pesepay.com/payment-methods/card-payments/.")]
public record CardDetails(
    string Number,
    string Cvv,
    string ExpiryDate,
    string? HolderName = null);
