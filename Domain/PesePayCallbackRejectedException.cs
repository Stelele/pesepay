namespace PesePay.Domain;

/// <summary>
/// A result callback whose <c>Authorization</c> header isn't this application's integration key,
/// so it didn't come from PesePay. Answer it with 401 and don't act on it. Unlike other
/// <see cref="PesePayException"/>s this says nothing about PesePay or your key being at fault.
/// </summary>
public sealed class PesePayCallbackRejectedException : PesePayException
{
    /// <summary>Creates the exception with a fixed message naming the wrong header.</summary>
    public PesePayCallbackRejectedException()
        : base("The callback's Authorization header is not this application's integration key.") { }
}
