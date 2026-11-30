namespace PesePay.Domain;

/// <summary>
/// The amounts and fees on a transaction, as PesePay returns them on make-payment,
/// check-payment and the result callback.
/// </summary>
/// <param name="Amount">The amount charged, before PesePay's fee. Compare this to your order total
/// before fulfilling. Under an <c>ADD_ON</c> split it includes the master merchant's share; see
/// <see cref="PaymentStatus.SplitPrincipalAmount"/>.</param>
/// <param name="CurrencyCode">Currency of the transaction, e.g. "USD".</param>
/// <param name="DefaultCurrencyAmount"><see cref="Amount"/> in the platform's default currency.</param>
/// <param name="DefaultCurrencyCode">The platform's default currency.</param>
/// <param name="TransactionServiceFee">PesePay's service fee.</param>
/// <param name="CustomerPayableAmount">What the customer actually pays (who carries the fee depends
/// on how the application is configured).</param>
/// <param name="TotalTransactionAmount">Total amount for the transaction.</param>
/// <param name="MerchantAmount">What you receive.</param>
public record AmountDetails(
    decimal Amount,
    string CurrencyCode,
    decimal? DefaultCurrencyAmount = null,
    string? DefaultCurrencyCode = null,
    decimal? TransactionServiceFee = null,
    decimal? CustomerPayableAmount = null,
    decimal? TotalTransactionAmount = null,
    decimal? MerchantAmount = null);
