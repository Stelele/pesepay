[![NuGet](https://img.shields.io/nuget/v/Stelele.PesePay?label=NuGet)](https://www.nuget.org/packages/Stelele.PesePay)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/Stelele/pesepay/blob/main/LICENSE)
[![Build](https://github.com/Stelele/pesepay/actions/workflows/ci.yml/badge.svg)](https://github.com/Stelele/pesepay/actions/workflows/ci.yml)

# PesePay for .NET

A .NET library for integrating with the PesePay payment gateway in Zimbabwe.

- **Zero third-party runtime dependencies** — only .NET BCL
- **Typed, enum-safe API** — compile-time safety for payment methods and currencies
- **All payment methods** — EcoCash, InnBucks, Visa, MasterCard, Zimswitch, Omari, PayGo across USD and ZiG

> **First time?** Get your sandbox integration key and encryption key from the PesePay dashboard.

---

## Quick Start

```csharp
using PesePay;
using PesePay.Domain;

var client = new PesePayClient(
    "YOUR_INTEGRATION_KEY",
    "YOUR_ENCRYPTION_KEY",
    EnvironmentType.Sandbox,
    resultUrl: "https://example.com/pesepay/callback",
    returnUrl: "https://example.com/payment/return");

var result = await client.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(
    Amount: 100m,
    Currency: CurrencyCode.USD,
    Reason: "Payment for order #789",
    MerchantReference: "ORDER-789"));

var data = result.Data!;
// Redirect the customer to PesePay's checkout
return Redirect(data.RedirectUrl.ToString());
```

---

## Installation

```shell
dotnet add package Stelele.PesePay
```

Requires .NET 8.0 SDK or later.

---

## Client Setup

### Without Dependency Injection

Create a single `PesePayClient` instance and reuse it — it is thread-safe and manages its own `HttpClient`.

```csharp
using PesePay;
using PesePay.Domain;

var client = new PesePayClient(
    integrationKey: "YOUR_INTEGRATION_KEY",
    encryptionKey: "YOUR_ENCRYPTION_KEY",
    environment: EnvironmentType.Sandbox,
    resultUrl: "https://example.com/pesepay/callback",
    returnUrl: "https://example.com/payment/return");
```

> **Note:** `resultUrl` must be a public HTTPS endpoint reachable by PesePay's servers. For local development, use ngrok or dev tunnels. `returnUrl` is required for redirect payments; `resultUrl` is required for both redirect and seamless. The `resultUrl` and `returnUrl` parameters are nullable in the constructor signature, but `InitiateRedirectPaymentAsync` and `InitiateSeamlessPaymentAsync` throw `PesePayException` at call time if the required URLs were not provided.

### With ASP.NET Core Dependency Injection

```csharp
// Program.cs — delegate-based
builder.Services.AddPesePay(options =>
{
    options.IntegrationKey = "YOUR_INTEGRATION_KEY";
    options.EncryptionKey = "YOUR_ENCRYPTION_KEY";
    options.Environment = EnvironmentType.Sandbox;
    options.ResultUrl = "https://example.com/pesepay/callback";
    options.ReturnUrl = "https://example.com/payment/return";
});

// Or bind from appsettings.json
builder.Services.AddPesePay(builder.Configuration.GetSection("PesePay"));
```

`appsettings.json`:
```json
{
  "PesePay": {
    "IntegrationKey": "YOUR_INTEGRATION_KEY",
    "EncryptionKey": "YOUR_ENCRYPTION_KEY",
    "Environment": "Sandbox",
    "ResultUrl": "https://example.com/pesepay/callback",
    "ReturnUrl": "https://example.com/payment/return"
  }
}
```

`IConfiguration.Bind` automatically converts the string `"Sandbox"` or `"Production"` to the `EnvironmentType` enum. The following keys are used (PascalCase): `IntegrationKey`, `EncryptionKey`, `Environment`, `ResultUrl`, `ReturnUrl`.

Then inject `IPesePayClient` into your controllers:

```csharp
public class PaymentController : ControllerBase
{
    private readonly IPesePayClient _pesepay;

    public PaymentController(IPesePayClient pesepay) => _pesepay = pesepay;
}
```

---

## Which Payment Flow Should I Use?

| Flow | Description | Use When | URLs Required |
|------|------------|----------|---------------|
| **Redirect** | PesePay hosts the checkout page. Customer is redirected to complete payment. | Card payments, or when you want minimal PCI scope. | `resultUrl` + `returnUrl` |
| **Seamless** | Server-to-server. You build the checkout UI. Customer receives a USSD push (mobile money) or enters card details on your page. | Mobile money (EcoCash, etc.), or when you want full UX control. | `resultUrl` |

**For production, prefer webhooks over polling** for payment status updates.

---

## Webhooks (Receiving Callbacks)

PesePay sends a POST request to your `resultUrl` when a payment completes. This is how you get notified of payment success without polling.

```csharp
[ApiController]
[Route("api/[controller]")]
public class PesePayController : ControllerBase
{
    [HttpPost("callback")]
    public async Task<IActionResult> Callback()
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync();

        // Request body is a JSON envelope: {"payload": "<base64-encrypted>"}
        var envelope = JsonSerializer.Deserialize<JsonElement>(body);
        var encryptedPayload = envelope.GetProperty("payload").GetString()!;

        // Decrypt with your encryption key
        var crypto = new AesCbcPayloadCrypto("YOUR_ENCRYPTION_KEY");
        var json = crypto.Decrypt(encryptedPayload);
        var status = JsonSerializer.Deserialize<PaymentStatus>(json)!;

        if (status.IsPaid)
        {
            // Fulfill the order
        }

        // Return 200 OK to acknowledge (otherwise PesePay retries)
        return Ok();
    }
}
```

> **Note:** Add `using PesePay.Crypto;` and `using PesePay.Domain;` for `AesCbcPayloadCrypto` and `PaymentStatus`.

> **Important:**
> - PesePay may send the same callback multiple times — always check `ReferenceNumber` and skip if already processed.
> - A successfully decrypted payload was encrypted with your shared secret key (AES-CBC, key length determines cipher strength). This provides confidentiality. Verify the payload structure and reference number after decryption.
> - **Keep your encryption key secret.** If compromised, rotate it in the PesePay dashboard and update your configuration.
> - For local development, use ngrok or dev tunnels to expose a public HTTPS endpoint.
> - If you cannot expose a public endpoint, use polling (see [Checking Payment Status](#checking-payment-status)) instead.

---

## Redirect Payment

Send the customer to PesePay's hosted checkout page.

```csharp
var client = new PesePayClient(
    "YOUR_INTEGRATION_KEY",
    "YOUR_ENCRYPTION_KEY",
    EnvironmentType.Sandbox,
    resultUrl: "https://example.com/pesepay/callback",
    returnUrl: "https://example.com/payment/return");

var result = await client.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(
    Amount: 100m,
    Currency: CurrencyCode.USD,
    Reason: "Payment for order #789",
    MerchantReference: "ORDER-789"));  // optional — use unique values for idempotency

var data = result.Data!;
// RedirectUrl is non-nullable — safe to dereference
return Redirect(data.RedirectUrl.ToString());
```

---

## Seamless Payment

Server-to-server for mobile money or card payments. Set either `PhoneNumber` **or** `Card` — never both.

### Mobile Money (EcoCash, PayGo)

```csharp
var client = new PesePayClient(
    "YOUR_INTEGRATION_KEY",
    "YOUR_ENCRYPTION_KEY",
    EnvironmentType.Sandbox,
    resultUrl: "https://example.com/pesepay/callback");

var result = await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
    Method: PaymentMethodCode.EcoCash,
    Currency: CurrencyCode.ZiG,
    Amount: 500m,
    Reason: "Invoice #456",
    MerchantReference: "ORDER-456",
    Email: "customer@example.com",
    CustomerName: "John Doe",
    PhoneNumber: "0771234567"));  // Zimbabwe mobile format: "077..." or "+263..."

if (result.Data is { IsPaid: true })
{
    // Payment successful
}
```

### InnBucks (show the customer a code)

InnBucks sends **no prompt** to the customer's phone. PesePay returns a short code and a QR image;
the customer dials `*569#` (or opens the InnBucks app), chooses Pay and enters the code, or scans the QR
with the app. Show both, then poll as usual.

```csharp
var result = await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
    Method: PaymentMethodCode.InnBucks,
    Currency: CurrencyCode.USD,
    Amount: 5m,
    Reason: "Invoice #457",
    MerchantReference: "ORDER-457",
    Email: "customer@example.com",
    PhoneNumber: "0771234567"));

var code = result.Data!.InnBucksCode;          // e.g. "774080501"
var qrPng = result.Data.InnBucksQrCodePng;     // base64 PNG, or null
// <img src="data:image/png;base64,{qrPng}"> plus "Dial *569#, choose Pay, enter {code}"
```

### Omari (collect the SMS code)

Omari also sends **no prompt**. Initiating the payment makes Omari text the customer a 6-digit code;
the wallet is only debited when you submit that code with `ChargeOmariOtpAsync`. Phone numbers are sent
in the international form Omari requires (`2637XXXXXXXX`), so `0771234567` is fine to pass.

```csharp
var result = await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
    Method: PaymentMethodCode.Omari,
    Currency: CurrencyCode.USD,
    Amount: 5m,
    Reason: "Invoice #458",
    MerchantReference: "ORDER-458",
    Email: "customer@example.com",
    PhoneNumber: "0771234567"));

// Ask the customer for the code in the SMS that quotes result.Data!.OmariOtpReference (e.g. "LK1V").
var charge = await client.ChargeOmariOtpAsync(result.Data!.ReferenceNumber, otpFromCustomer);
if (charge.Data is { IsPaid: true })
{
    // Paid. Confirm with CheckPaymentStatusAsync or your result callback as usual.
}
```

> **Note:** a wrong code ends the transaction (`DECLINED` / `AUTHORIZATION_FAILED`); start a new payment.
> `ChargeOmariOtpAsync` is production-only: the PesePay sandbox has no Omari (or InnBucks).

### Amount limits

`InitiateSeamlessPaymentAsync` checks the amount against PesePay's current minimum and maximum for the
method and throws `PesePayException` if it's outside them. The limits come from `GetPaymentMethodsAsync`
(cached for an hour), not from the docs, which lag behind: the live EcoCash USD minimum is $0.01 although
the docs say $1. If the limits can't be fetched, the payment goes ahead and PesePay decides.

### Card (Visa, MasterCard, Zimswitch)

```csharp
var client = new PesePayClient(
    "YOUR_INTEGRATION_KEY",
    "YOUR_ENCRYPTION_KEY",
    EnvironmentType.Sandbox,
    resultUrl: "https://example.com/pesepay/callback");

var result = await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
    Method: PaymentMethodCode.Visa,
    Currency: CurrencyCode.USD,
    Amount: 10m,
    Reason: "Card payment",
    MerchantReference: "ORDER-789",
    Email: "customer@example.com",
    CustomerName: "John Doe",
    Card: new CardDetails(
        Number: "4867960000005461",     // digits only
        Cvv: "608",                      // 3-4 digits
        ExpiryDate: "12/30",            // format: MM/YY
        HolderName: "John Doe")));       // optional

if (result.Data is { IsPaid: true })
{
    // Payment successful
}
```

> **Warning:** If both `Card` and `PhoneNumber` are set, `Card` takes priority silently — always set only one.
>
> `PaymentResponse.RedirectUrl` is nullable (null on seamless mobile money). Check before dereferencing.
>
> **PCI note:** Never log card details.

---

## Payment Method Codes

| Enum Value | USD | ZiG |
|-----------|-----|-----|
| `PaymentMethodCode.EcoCash` | PZW211 | PZW201 |
| `PaymentMethodCode.InnBucks` | PZW212 | — |
| `PaymentMethodCode.Visa` | PZW204 | — |
| `PaymentMethodCode.MasterCard` | PZW205 | — |
| `PaymentMethodCode.Zimswitch` | PZW215 | — |
| `PaymentMethodCode.Omari` | PZW216 | — |
| `PaymentMethodCode.PayGo` | — | PZW210 |

> Call `GetPaymentMethodsAsync` for the full current list. This table covers the most common methods. ZWL is deprecated — use **ZiG** (Zimbabwe Gold) instead.

---

## Dynamic Discovery

### Get Active Currencies

```csharp
var result = await client.GetActiveCurrenciesAsync();
foreach (var currency in result.Data!)
{
    Console.WriteLine($"{currency.Code}: {currency.Name} (active: {currency.IsActive})");
}
```

### Get Payment Methods by Currency

```csharp
var result = await client.GetPaymentMethodsAsync("ZiG");
foreach (var method in result.Data!)
{
    Console.WriteLine($"{method.Code}: {method.Name}");
    Console.WriteLine($"  Min: {method.MinimumAmount}, Max: {method.MaximumAmount}");
    foreach (var field in method.RequiredFields)
        Console.WriteLine($"  Required: {field.DisplayName} ({field.FieldType})");
}
```

---

## Checking Payment Status

### By Reference Number

```csharp
var result = await client.CheckPaymentStatusAsync("REF123");

if (result.Data is { IsPaid: true })
{
    // Payment successful
}
```

### By Poll URL

```csharp
// Store pollUrl from the payment response, convert back to Uri when reading
var result = await client.PollPaymentAsync(new Uri(storedPollUrl));
```

> **Polling guidance:** Poll every 10 seconds. If still pending after 30 minutes, treat as failed and investigate. Check PesePay docs for method-specific timeouts. For production, prefer webhooks over polling.
>
> **Note:** `PesepayResult<T>.IsSuccess` is always `true` when no exception is thrown. The `IsSuccess` property and `Fail()` factory exist for API resilience but are not typically needed. Checking `IsSuccess` is harmless but unnecessary — a result without a thrown exception means success.

---

## Environment Switching

Change `EnvironmentType.Sandbox` to `EnvironmentType.Production` and swap to your production keys. Never commit production keys to source control.

```csharp
// Development (from appsettings.Development.json)
builder.Services.AddPesePay(builder.Configuration.GetSection("PesePay"));

// Production — keys come from environment variables or a secrets manager
builder.Services.AddPesePay(options =>
{
    options.IntegrationKey = Environment.GetEnvironmentVariable("PESEPAY_INTEGRATION_KEY")!;
    options.EncryptionKey = Environment.GetEnvironmentVariable("PESEPAY_ENCRYPTION_KEY")!;
    options.Environment = EnvironmentType.Production;
    options.ResultUrl = "https://yourdomain.com/pesepay/callback";
    options.ReturnUrl = "https://yourdomain.com/payment/return";
});
```

---

## Cancellation & Timeout

All async methods accept a `CancellationToken`. The `HttpClient` has a 30-second hard timeout. Pass a shorter token to cancel before the HTTP timeout fires.

```csharp
var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

try
{
    var result = await client.InitiateRedirectPaymentAsync(
        new RedirectPaymentRequest(Amount: 100m, Currency: CurrencyCode.USD, Reason: "Order", MerchantReference: "REF"),
        cts.Token);
}
catch (OperationCanceledException)
{
    // Request timed out
}
```

---

## Error Handling

All failure paths throw `PesePayException` (wraps `HttpRequestException` for transport errors, thrown directly for configuration errors). Catch `PesePayException` for all failure cases.

```csharp
try
{
    var result = await client.InitiateRedirectPaymentAsync(
        new RedirectPaymentRequest(100m, CurrencyCode.USD, "Order #123", "REF001"));

    // No exception = success — use result.Data directly
    var redirectUrl = result.Data!.RedirectUrl;
}
catch (PesePayException ex)
{
    Console.WriteLine($"Payment error: {ex.Message}");
}
```

> **Known limitations:** Malformed JSON responses may throw `JsonException`. Wrong encryption keys surface as deserialization errors. For production robustness, consider adding a Polly retry policy — the library has no built-in retries.

---

## Full API Reference

[API Reference](https://stelele.github.io/pesepay/) — complete type and method documentation for `IPesePayClient`, request/response models, enums, and crypto utilities.