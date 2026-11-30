using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PesePay.Crypto;
using PesePay.Domain;

namespace PesePay;

public class PesePayClient : IPesePayClient
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IPayloadCrypto _crypto;
    private readonly HttpClient _httpClient;
    private readonly string? _resultUrl;
    private readonly string? _returnUrl;
    private readonly EnvironmentType _environment;

    // Per-currency amount limits from GetPaymentMethodsAsync, keyed by PesePay method code.
    // PesePay changes limits without updating its docs (live EcoCash USD allows $0.01 where the
    // docs say $1), so they are read from the API rather than hard-coded.
    private readonly ConcurrentDictionary<CurrencyCode, (DateTimeOffset FetchedAt, Dictionary<string, (decimal Min, decimal Max)> ByCode)> _limits = new();
    private static readonly TimeSpan LimitsLifetime = TimeSpan.FromHours(1);

    // After a failed read the check is skipped for this long instead of retrying the
    // payment-methods call (up to the client timeout) before every payment.
    private static readonly TimeSpan FailedLimitsLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Omari's second step: posting the customer's SMS code here is what debits the wallet.
    /// Outside the payments-engine API (plain JSON, no encryption) and production-only.
    /// </summary>
    internal const string OmariChargeUrl = "https://api.pesepay.com/api/omari/v1/payments/charge";

    public PesePayClient(
        string integrationKey,
        string encryptionKey,
        EnvironmentType environment = EnvironmentType.Sandbox,
        string? resultUrl = null,
        string? returnUrl = null)
    {
        _crypto = new AesCbcPayloadCrypto(encryptionKey);
        _resultUrl = resultUrl;
        _returnUrl = returnUrl;
        _environment = environment;

        _httpClient = new HttpClient
        {
            BaseAddress = new Uri(GetBaseUrl(environment)),
            Timeout = TimeSpan.FromSeconds(30)
        };
        _httpClient.DefaultRequestHeaders.Add("authorization", integrationKey);
    }

    internal PesePayClient(
        IPayloadCrypto crypto,
        HttpClient httpClient,
        EnvironmentType environment = EnvironmentType.Sandbox,
        string? resultUrl = null,
        string? returnUrl = null)
    {
        _crypto = crypto;
        _httpClient = httpClient;
        _httpClient.BaseAddress ??= new Uri(GetBaseUrl(environment));
        _resultUrl = resultUrl;
        _returnUrl = returnUrl;
        _environment = environment;
    }

    private static string GetBaseUrl(EnvironmentType environment) => environment switch
    {
        EnvironmentType.Production => "https://api.pesepay.com/api/payments-engine/",
        EnvironmentType.Sandbox => "https://api.test.sandbox.pesepay.com/payments-engine/",
        _ => throw new ArgumentOutOfRangeException(nameof(environment))
    };

    private string MakePaymentPath => "v2/payments/make-payment";

    private static readonly Dictionary<(PaymentMethodCode, CurrencyCode), string> _methodCodes = new()
    {
        [(PaymentMethodCode.EcoCash, CurrencyCode.USD)] = "PZW211",
        [(PaymentMethodCode.EcoCash, CurrencyCode.ZiG)] = "PZW201",
        [(PaymentMethodCode.InnBucks, CurrencyCode.USD)] = "PZW212",
        [(PaymentMethodCode.Visa, CurrencyCode.USD)] = "PZW204",
        [(PaymentMethodCode.MasterCard, CurrencyCode.USD)] = "PZW205",
        [(PaymentMethodCode.Zimswitch, CurrencyCode.USD)] = "PZW215",
        [(PaymentMethodCode.Omari, CurrencyCode.USD)] = "PZW216",
        [(PaymentMethodCode.PayGo, CurrencyCode.ZiG)] = "PZW210",
    };

    internal static string GetPaymentMethodCode(PaymentMethodCode method, CurrencyCode currency)
    {
        if (_methodCodes.TryGetValue((method, currency), out var code))
            return code;

        throw new PesePayException($"Payment method {method} is not available for {currency}.");
    }

    /// <summary>
    /// A Zimbabwe mobile number in the international form Omari requires (2637XXXXXXXX).
    /// Omari rejects the local form (0771234567). Accepts 0771234567, 771234567,
    /// +263 77 123 4567 and 00263771234567; anything else throws, since Omari would refuse it.
    /// </summary>
    internal static string ToOmariMsisdn(string phoneNumber)
    {
        var digits = new string(phoneNumber.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("00263", StringComparison.Ordinal))
            digits = digits[2..];
        if (digits.Length == 9 && digits.StartsWith('7'))
            digits = "263" + digits;
        else if (digits.StartsWith('0') && digits.Length == 10)
            digits = "263" + digits[1..];

        if (digits.Length == 12 && digits.StartsWith("2637", StringComparison.Ordinal))
            return digits;
        throw new PesePayException(
            $"'{phoneNumber}' is not a Zimbabwe mobile number Omari accepts (07XXXXXXXX or 2637XXXXXXXX).");
    }

    /// <summary>
    /// Throws if <paramref name="amount"/> is outside PesePay's current range for the method.
    /// PesePay otherwise rejects it with a bare 400. If the limits can't be fetched the check is
    /// skipped and PesePay remains the judge.
    /// </summary>
    private async Task EnsureAmountInRangeAsync(
        PaymentMethodCode method, string methodCode, CurrencyCode currency, decimal amount, CancellationToken ct)
    {
        var limits = await GetLimitsAsync(currency, ct);
        if (limits is null || !limits.TryGetValue(methodCode, out var range))
            return;
        if (amount < range.Min || amount > range.Max)
            throw new PesePayException(
                $"{method} payments must be between {range.Min:0.00} and {range.Max:0.00} {currency}.");
    }

    private async Task<Dictionary<string, (decimal Min, decimal Max)>?> GetLimitsAsync(
        CurrencyCode currency, CancellationToken ct)
    {
        if (_limits.TryGetValue(currency, out var cached))
        {
            var lifetime = cached.ByCode.Count > 0 ? LimitsLifetime : FailedLimitsLifetime;
            if (DateTimeOffset.UtcNow - cached.FetchedAt < lifetime)
                return cached.ByCode;
        }

        Dictionary<string, (decimal Min, decimal Max)> byCode = [];
        try
        {
            var result = await GetPaymentMethodsAsync(currency.ToString(), ct);
            if (result.IsSuccess && result.Data is not null)
                byCode = result.Data
                    .Where(m => !string.IsNullOrEmpty(m.Code) && m.MaximumAmount > 0)
                    .GroupBy(m => m.Code)
                    .ToDictionary(g => g.Key, g => (g.First().MinimumAmount, g.First().MaximumAmount));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable limits: PesePay stays the judge. Remembered (empty) below.
        }

        _limits[currency] = (DateTimeOffset.UtcNow, byCode);
        return byCode;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException(
                $"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}). Body: {body}");
        }
    }

    private string DecryptResponsePayload(string responseBody)
    {
        var raw = JsonSerializer.Deserialize<JsonElement>(responseBody);
        if (raw.TryGetProperty("payload", out var payloadElement))
        {
            try
            {
                return _crypto.Decrypt(payloadElement.GetString()!);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return responseBody;
            }
        }

        return responseBody;
    }

    public async Task<PesepayResult<InitiateResponse>> InitiateRedirectPaymentAsync(
        RedirectPaymentRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_resultUrl))
            throw new PesePayException("Result URL has not been specified.");

        if (string.IsNullOrEmpty(_returnUrl))
            throw new PesePayException("Return URL has not been specified.");

        var transaction = new Transaction(
            new Amount(request.Amount, request.Currency),
            request.Reason,
            request.MerchantReference)
        {
            ResultUrl = _resultUrl,
            ReturnUrl = _returnUrl
        };

        var payload = _crypto.Encrypt(JsonSerializer.Serialize(transaction, _jsonOptions));

        try
        {
            var content = new StringContent(
                JsonSerializer.Serialize(new { payload }, _jsonOptions),
                Encoding.UTF8,
                "application/json");

            var response = await _httpClient.PostAsync("v1/payments/initiate", content, ct);
            await EnsureSuccessAsync(response);

            var responseBody = await response.Content.ReadAsStringAsync(ct);
            var json = DecryptResponsePayload(responseBody);
            var result = JsonSerializer.Deserialize<InitiateResponse>(json, _jsonOptions)!;

            return PesepayResult<InitiateResponse>.Ok(result);
        }
        catch (HttpRequestException ex)
        {
            throw new PesePayException(ex.Message, ex);
        }
    }

    public async Task<PesepayResult<PaymentResponse>> InitiateSeamlessPaymentAsync(
        SeamlessPaymentRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_resultUrl))
            throw new PesePayException("Result URL has not been specified.");

        var methodCode = GetPaymentMethodCode(request.Method, request.Currency);
        await EnsureAmountInRangeAsync(request.Method, methodCode, request.Currency, request.Amount, ct);

        var phoneNumber = request.Method == PaymentMethodCode.Omari && !string.IsNullOrEmpty(request.PhoneNumber)
            ? ToOmariMsisdn(request.PhoneNumber)
            : request.PhoneNumber;
        var customer = new Customer(request.Email, phoneNumber, request.CustomerName);
        var payment = new Payment(request.Currency, methodCode, customer)
        {
            ResultUrl = _resultUrl,
            ReturnUrl = _returnUrl,
            ReasonForPayment = request.Reason,
            AmountDetails = new Amount(request.Amount, request.Currency),
            MerchantReference = request.MerchantReference
        };

        var fields = new Dictionary<string, string>();

        if (request.Card != null)
        {
            fields["creditCardNumber"] = request.Card.Number;
            fields["creditCardSecurityNumber"] = request.Card.Cvv;
            fields["creditCardExpiryDate"] = request.Card.ExpiryDate;
            if (!string.IsNullOrEmpty(request.Card.HolderName))
                fields["creditCardHolder"] = request.Card.HolderName;
        }
        else if (!string.IsNullOrEmpty(phoneNumber))
        {
            fields["customerPhoneNumber"] = phoneNumber;
        }
        else
        {
            throw new PesePayException(
                "Seamless payment requires either a Card (for card payments) or PhoneNumber (for mobile money).");
        }

        payment.PaymentMethodRequiredFields = fields;
        payment.PaymentRequestFields = fields;

        var payload = _crypto.Encrypt(JsonSerializer.Serialize(payment, _jsonOptions));

        try
        {
            var content = new StringContent(
                JsonSerializer.Serialize(new { payload }, _jsonOptions),
                Encoding.UTF8,
                "application/json");

            var response = await _httpClient.PostAsync(MakePaymentPath, content, ct);
            await EnsureSuccessAsync(response);

            var responseBody = await response.Content.ReadAsStringAsync(ct);
            var json = DecryptResponsePayload(responseBody);
            var result = JsonSerializer.Deserialize<PaymentResponse>(json, _jsonOptions)!;

            return PesepayResult<PaymentResponse>.Ok(result);
        }
        catch (HttpRequestException ex)
        {
            throw new PesePayException(ex.Message, ex);
        }
    }

    public async Task<PesepayResult<OmariChargeResponse>> ChargeOmariOtpAsync(
        string referenceNumber, string otp, CancellationToken ct = default)
    {
        if (_environment != EnvironmentType.Production)
            throw new PesePayException("Omari is not available in the PesePay sandbox.");
        if (string.IsNullOrWhiteSpace(referenceNumber))
            throw new PesePayException("A payment reference number is required.");
        otp = (otp ?? "").Trim();
        if (otp.Length != 6 || !otp.All(char.IsAsciiDigit))
            throw new PesePayException("The Omari code must be the 6 digits from the SMS.");

        try
        {
            var content = new StringContent(
                JsonSerializer.Serialize(new { otp, referenceNumber }, _jsonOptions),
                Encoding.UTF8,
                "application/json");
            var response = await _httpClient.PostAsync(new Uri(OmariChargeUrl), content, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            // A refused code can come back as a 4xx with a JSON body; that body is the answer.
            OmariChargeResponse? result = null;
            try
            {
                result = JsonSerializer.Deserialize<OmariChargeResponse>(body, _jsonOptions);
            }
            catch (JsonException)
            {
            }

            // Without a status the reply isn't a charge result, even on a 2xx: callers must be
            // able to tell "declined" from "couldn't read the answer".
            if (result?.TransactionStatus is null)
                throw new HttpRequestException(
                    $"Unreadable Omari charge response: {(int)response.StatusCode} ({response.ReasonPhrase}). Body: {body}");

            return PesepayResult<OmariChargeResponse>.Ok(result);
        }
        catch (HttpRequestException ex)
        {
            throw new PesePayException(ex.Message, ex);
        }
    }

    public async Task<PesepayResult<PaymentStatus>> CheckPaymentStatusAsync(
        string referenceNumber, CancellationToken ct = default)
    {
        var url = $"v1/payments/check-payment?referenceNumber={Uri.EscapeDataString(referenceNumber)}";
        return await PollPaymentAsync(new Uri(url, UriKind.Relative), ct);
    }

    public async Task<PesepayResult<PaymentStatus>> PollPaymentAsync(
        Uri pollUrl, CancellationToken ct = default)
    {
        try
        {
            var response = await _httpClient.GetAsync(pollUrl, ct);
            await EnsureSuccessAsync(response);

            var responseBody = await response.Content.ReadAsStringAsync(ct);
            var json = DecryptResponsePayload(responseBody);
            var result = JsonSerializer.Deserialize<PaymentStatus>(json, _jsonOptions)!;

            return PesepayResult<PaymentStatus>.Ok(result);
        }
        catch (HttpRequestException ex)
        {
            throw new PesePayException(ex.Message, ex);
        }
    }

    public async Task<PesepayResult<List<CurrencyInfo>>> GetActiveCurrenciesAsync(
        CancellationToken ct = default)
    {
        try
        {
            var response = await _httpClient.GetAsync("v1/currencies/active", ct);
            await EnsureSuccessAsync(response);

            var responseBody = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<List<CurrencyInfo>>(responseBody, _jsonOptions)!;

            return PesepayResult<List<CurrencyInfo>>.Ok(result);
        }
        catch (HttpRequestException ex)
        {
            throw new PesePayException(ex.Message, ex);
        }
    }

    public async Task<PesepayResult<List<PaymentMethodInfo>>> GetPaymentMethodsAsync(
        string currencyCode, CancellationToken ct = default)
    {
        try
        {
            var url = $"v1/payment-methods/for-currency?currencyCode={Uri.EscapeDataString(currencyCode)}";
            var response = await _httpClient.GetAsync(url, ct);
            await EnsureSuccessAsync(response);

            var responseBody = await response.Content.ReadAsStringAsync(ct);
            var result = JsonSerializer.Deserialize<List<PaymentMethodInfo>>(responseBody, _jsonOptions)!;

            return PesepayResult<List<PaymentMethodInfo>>.Ok(result);
        }
        catch (HttpRequestException ex)
        {
            throw new PesePayException(ex.Message, ex);
        }
    }
}
