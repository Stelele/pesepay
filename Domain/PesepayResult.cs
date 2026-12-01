namespace PesePay.Domain;

/// <summary>
/// The outcome of a <see cref="IPesePayClient"/> call. Failures PesePay reports are thrown as
/// <see cref="PesePayException"/>, so a returned result is normally successful.
/// </summary>
/// <typeparam name="T">The reply type.</typeparam>
public class PesepayResult<T>
    where T : notnull
{
    /// <summary>True when the call succeeded and <see cref="Data"/> is set.</summary>
    public bool IsSuccess { get; }

    /// <summary>PesePay's reply; null when the call failed.</summary>
    public T? Data { get; }

    /// <summary>Why the call failed; null on success.</summary>
    public string? ErrorMessage { get; }

    private PesepayResult(bool isSuccess, T? data, string? errorMessage)
    {
        IsSuccess = isSuccess;
        Data = data;
        ErrorMessage = errorMessage;
    }

    /// <summary>Creates a successful result.</summary>
    /// <param name="data">PesePay's reply.</param>
    public static PesepayResult<T> Ok(T data) =>
        new(true, data, null);

    /// <summary>Creates a failed result.</summary>
    /// <param name="errorMessage">Why the call failed.</param>
    public static PesepayResult<T> Fail(string errorMessage) =>
        new(false, default, errorMessage);
}
