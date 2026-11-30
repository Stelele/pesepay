namespace PesePay.Domain;

/// <summary>
/// Response from <see cref="IPesePayClient.ChargeOmariOtpAsync"/>.
/// </summary>
/// <param name="ReferenceNumber">The payment reference number.</param>
/// <param name="TransactionStatus">Raw status: "SUCCESS" when the wallet was debited. A wrong code ends
/// the transaction (typically "DECLINED" or "AUTHORIZATION_FAILED"); start a new payment.</param>
/// <param name="PaymentProviderMessage">Omari's message, e.g. why the code was refused.</param>
/// <param name="PaymentProviderStatus">Omari's own status value.</param>
/// <param name="PaymentProviderReference">Omari's reference for the charge.</param>
public record OmariChargeResponse(
    string? ReferenceNumber,
    string? TransactionStatus,
    string? PaymentProviderMessage = null,
    string? PaymentProviderStatus = null,
    string? PaymentProviderReference = null)
{
    /// <summary>True if the wallet was debited (<see cref="TransactionStatus"/> is "SUCCESS").</summary>
    public bool IsPaid => TransactionStatuses.IsPaid(TransactionStatus);

    /// <summary>True once the status is final. A wrong code ends the payment; start a new one.</summary>
    public bool IsTerminal => TransactionStatuses.IsTerminal(TransactionStatus);
}
