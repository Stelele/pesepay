namespace PesePay.Domain;

/// <summary>
/// Every value <c>transactionStatus</c> can hold, and whether it is final.
/// See https://developers.pesepay.com/resources/transaction-statuses/.
/// </summary>
public static class TransactionStatuses
{
    /// <summary>Transaction has been initiated (301). In progress.</summary>
    public const string Initiated = "INITIATED";
    /// <summary>Transaction is being processed (302). In progress.</summary>
    public const string Processing = "PROCESSING";
    /// <summary>Transaction is pending processing (303). In progress; e.g. an Omari OTP not yet submitted.</summary>
    public const string Pending = "PENDING";
    /// <summary>Transaction is partially paid (315). In progress: not final, and no callback fires for it.</summary>
    public const string PartiallyPaid = "PARTIALLY_PAID";

    /// <summary>Paid (304). The only status that means you were paid.</summary>
    public const string Success = "SUCCESS";

    /// <summary>Failed (300). On a large EcoCash payment this can mean a reversal failed: reconcile it.</summary>
    public const string Failed = "FAILED";
    /// <summary>Terminated (305).</summary>
    public const string Terminated = "TERMINATED";
    /// <summary>Timed out (306).</summary>
    public const string TimeOut = "TIME_OUT";
    /// <summary>Closed (307).</summary>
    public const string Closed = "CLOSED";
    /// <summary>Closed by PesePay because the transaction's period elapsed (also 307).</summary>
    public const string ClosedPeriodElapsed = "CLOSED_PERIOD_ELAPSED";
    /// <summary>Insufficient funds (308).</summary>
    public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
    /// <summary>Cancelled (309).</summary>
    public const string Cancelled = "CANCELLED";
    /// <summary>An error occurred (310).</summary>
    public const string Error = "ERROR";
    /// <summary>Declined by the service provider (311).</summary>
    public const string Declined = "DECLINED";
    /// <summary>Authorization failed at the customer's provider (312).</summary>
    public const string AuthorizationFailed = "AUTHORIZATION_FAILED";
    /// <summary>The payment provider was unavailable (313).</summary>
    public const string ServiceUnavailable = "SERVICE_UNAVAILABLE";
    /// <summary>A previously successful payment was reversed (314).</summary>
    public const string Reversed = "REVERSED";

    private static readonly HashSet<string> InProgress =
        new(StringComparer.Ordinal) { Initiated, Processing, Pending, PartiallyPaid };

    private static readonly HashSet<string> NotPaid = new(StringComparer.Ordinal)
    {
        Failed, Terminated, TimeOut, Closed, ClosedPeriodElapsed, InsufficientFunds,
        Cancelled, Error, Declined, AuthorizationFailed, ServiceUnavailable, Reversed,
    };

    /// <summary>True only for <see cref="Success"/>.</summary>
    public static bool IsPaid(string? status) => status == Success;

    /// <summary>
    /// True once the status will not change again: stop polling. An unknown or missing status
    /// is treated as not final, so a status PesePay adds later keeps you polling rather than
    /// silently giving up.
    /// </summary>
    public static bool IsTerminal(string? status) =>
        status is not null && (status == Success || NotPaid.Contains(status));

    /// <summary>True for a final status other than <see cref="Success"/>.</summary>
    public static bool IsTerminalNotPaid(string? status) => status is not null && NotPaid.Contains(status);

    /// <summary>True for the documented in-progress statuses.</summary>
    public static bool IsInProgress(string? status) => status is not null && InProgress.Contains(status);
}
