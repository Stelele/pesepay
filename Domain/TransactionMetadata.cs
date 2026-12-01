using System.Text.Json;
using System.Text.RegularExpressions;

namespace PesePay.Domain;

/// <summary>
/// Reads the method-specific values PesePay puts in <c>transactionMetadata</c>
/// for payment methods that have no approval prompt on the customer's phone.
/// </summary>
/// <remarks>
/// PesePay's docs don't name these fields; they were read off live
/// make-payment replies (2026-11-30):
/// <list type="bullet">
/// <item><description>InnBucks: <c>code</c> (9-digit short code for *569# or the app) and
/// <c>qrCode</c> (base64 PNG of the same, for the InnBucks app to scan).</description></item>
/// <item><description>Omari: <c>otpReference</c>, the reference quoted in the SMS that carries
/// the 6-digit code (see <see cref="IPesePayClient.ChargeOmariOtpAsync"/>).</description></item>
/// </list>
/// </remarks>
internal static partial class TransactionMetadata
{
    [GeneratedRegex("^[A-Za-z0-9+/]+={0,2}$")]
    private static partial Regex Base64();

    internal static string? Text(IReadOnlyDictionary<string, JsonElement>? metadata, string key)
    {
        if (metadata is null || !metadata.TryGetValue(key, out var value))
            return null;

        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    internal static decimal? Decimal(IReadOnlyDictionary<string, JsonElement>? metadata, string key) =>
        decimal.TryParse(Text(metadata, key), System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    /// <summary>The QR only ever ends up in a <c>data:</c> URL, so anything but base64 is dropped.</summary>
    internal static string? Base64Png(IReadOnlyDictionary<string, JsonElement>? metadata, string key)
    {
        var text = Text(metadata, key);
        return text is not null && Base64().IsMatch(text) ? text : null;
    }
}
