using PesePay.Domain;

namespace PesePay;

/// <summary>
/// Client for interacting with the PesePay payment gateway.
/// Supports redirect payments, seamless payments, and payment status checking.
/// </summary>
/// <remarks>
/// Use <see cref="ServiceCollectionExtensions.AddPesePay(Microsoft.Extensions.DependencyInjection.IServiceCollection, Action{PesePayConfiguration})"/>
/// for ASP.NET Core dependency injection, or construct directly with integration/encryption keys.
/// </remarks>
public interface IPesePayClient
{
    /// <summary>
    /// Initiates a redirect transaction where the customer is sent to a
    /// PesePay-hosted payment page.
    /// </summary>
    /// <param name="request">The redirect payment request details.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A result containing the redirect URL, reference number, and poll URL on success.</returns>
    Task<PesepayResult<InitiateResponse>> InitiateRedirectPaymentAsync(
        RedirectPaymentRequest request, CancellationToken ct = default);

    /// <summary>
    /// Makes a seamless (server-to-server) wallet payment: EcoCash, InnBucks, Omari or PayGo.
    /// Cards are not available this way; use <see cref="InitiateRedirectPaymentAsync"/>.
    /// </summary>
    /// <param name="request">The seamless payment request details.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A result containing the reference number, poll URL, and payment status on success.</returns>
    /// <remarks>
    /// <para>The amount is checked against PesePay's current range for the method (fetched from
    /// <see cref="GetPaymentMethodsAsync"/> and cached for an hour) and a <see cref="PesePayException"/>
    /// is thrown if it is outside it. EcoCash has only a minimum: above its ceiling PesePay collects
    /// the payment in parts, one PIN prompt each.</para>
    /// <para>A 200 does not mean paid: the status is usually still in progress. Wait for the callback
    /// or poll until <see cref="PaymentResponse.IsTerminal"/>.</para>
    /// <para>InnBucks and Omari send no approval prompt to the phone. For InnBucks, show the customer
    /// <see cref="PaymentResponse.InnBucksCode"/> (and/or <see cref="PaymentResponse.InnBucksQrCodePng"/>).
    /// For Omari, collect the SMS code and call <see cref="ChargeOmariOtpAsync"/>; Omari phone numbers
    /// are sent as 2637XXXXXXXX.</para>
    /// </remarks>
    Task<PesepayResult<PaymentResponse>> InitiateSeamlessPaymentAsync(
        SeamlessPaymentRequest request, CancellationToken ct = default);

    /// <summary>
    /// Omari's second step. Omari sends no approval prompt: <see cref="InitiateSeamlessPaymentAsync"/>
    /// only makes Omari text the customer a 6-digit code (quoting <see cref="PaymentResponse.OmariOtpReference"/>).
    /// Posting that code here is what debits the wallet.
    /// </summary>
    /// <remarks>
    /// Production only: the PesePay sandbox has no Omari. A wrong code ends the transaction
    /// (typically "DECLINED" or "AUTHORIZATION_FAILED"); start a new payment rather than retry.
    /// Confirm the outcome with <see cref="CheckPaymentStatusAsync"/> or the result callback.
    /// </remarks>
    /// <param name="referenceNumber">The <see cref="PaymentResponse.ReferenceNumber"/> of the Omari payment.</param>
    /// <param name="otp">The 6-digit code from the customer's SMS.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<PesepayResult<OmariChargeResponse>> ChargeOmariOtpAsync(
        string referenceNumber, string otp, CancellationToken ct = default);

    /// <summary>
    /// Handles a result callback: checks the <c>Authorization</c> header against this client's
    /// integration key, reads the reference number from the plain-JSON body, and returns
    /// PesePay's authenticated status for it. Act on the returned status, not on the callback body.
    /// </summary>
    /// <remarks>
    /// <para>PesePay posts the callback once, unsigned and unencrypted, when a transaction reaches a
    /// final status, and never retries; run a reconciliation job with
    /// <see cref="CheckPaymentStatusAsync"/> as well. See https://developers.pesepay.com/webhooks/verifying-callbacks/.</para>
    /// <para>A missing header is allowed (PesePay occasionally can't send one); a wrong one throws
    /// <see cref="PesePayCallbackRejectedException"/> (answer 401). A body that isn't a PesePay
    /// result, or a client built without an integration key, throws <see cref="PesePayException"/>. Before fulfilling,
    /// match the reference to your order, compare <see cref="PaymentStatus.AmountDetails"/> with it,
    /// and skip references you have already processed.</para>
    /// </remarks>
    /// <param name="body">The raw request body.</param>
    /// <param name="authorizationHeader">The request's <c>Authorization</c> header, or null.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<PesepayResult<PaymentStatus>> VerifyCallbackAsync(
        string body, string? authorizationHeader, CancellationToken ct = default);

    /// <summary>
    /// Checks the status of a payment by its reference number.
    /// </summary>
    /// <param name="referenceNumber">The payment reference number.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<PesepayResult<PaymentStatus>> CheckPaymentStatusAsync(
        string referenceNumber, CancellationToken ct = default);

    /// <summary>
    /// Checks the status of a payment by its poll URL.
    /// </summary>
    /// <param name="pollUrl">The poll URL from the payment response.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<PesepayResult<PaymentStatus>> PollPaymentAsync(
        Uri pollUrl, CancellationToken ct = default);

    /// <summary>
    /// Gets the currently active currencies on the PesePay gateway.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    Task<PesepayResult<List<CurrencyInfo>>> GetActiveCurrenciesAsync(
        CancellationToken ct = default);

    /// <summary>
    /// Gets payment methods available for a given currency.
    /// </summary>
    /// <param name="currencyCode">The currency code (e.g. "USD" or "ZWL").</param>
    /// <param name="ct">Cancellation token.</param>
    Task<PesepayResult<List<PaymentMethodInfo>>> GetPaymentMethodsAsync(
        string currencyCode, CancellationToken ct = default);
}
