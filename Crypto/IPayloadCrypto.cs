namespace PesePay.Crypto;

/// <summary>
/// Encrypts request bodies and decrypts reply bodies for PesePay's payments-engine API, which
/// exchanges JSON inside a base64 <c>payload</c> field.
/// </summary>
public interface IPayloadCrypto
{
    /// <summary>Encrypts a JSON request body.</summary>
    /// <param name="jsonPayload">The plain JSON to send.</param>
    /// <returns>The base64 ciphertext to put in the request's <c>payload</c>.</returns>
    string Encrypt(string jsonPayload);

    /// <summary>Decrypts a reply's <c>payload</c>.</summary>
    /// <param name="base64Payload">The base64 ciphertext PesePay returned.</param>
    /// <returns>The plain JSON.</returns>
    string Decrypt(string base64Payload);
}
