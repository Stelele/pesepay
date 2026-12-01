using System.Net;

namespace PesePay.Domain;

/// <summary>
/// Any PesePay failure: a rejected request, a transport error, or a configuration error.
/// </summary>
public class PesePayException : Exception
{
    /// <summary>Creates an exception for a failure PesePay didn't answer, such as a configuration error.</summary>
    /// <param name="message">What went wrong.</param>
    public PesePayException(string message) : base(message) { }

    /// <summary>
    /// Creates an exception wrapping another; when <paramref name="inner"/> is an
    /// <see cref="HttpRequestException"/>, its status becomes <see cref="StatusCode"/>.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="inner">The underlying failure.</param>
    public PesePayException(string message, Exception inner) : base(message, inner)
    {
        StatusCode = (inner as HttpRequestException)?.StatusCode;
    }

    /// <summary>
    /// The HTTP status PesePay answered with, when it answered. PesePay has no error codes beyond
    /// this, so branch on it (400 = fix the request, 401/403 = check the key, 404 = unknown
    /// reference, 500 = server or decryption failure) and log <see cref="Exception.Message"/>.
    /// Null for transport and configuration errors.
    /// </summary>
    public HttpStatusCode? StatusCode { get; }
}
