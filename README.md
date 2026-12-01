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
| **Redirect** | PesePay hosts the checkout page. Customer is redirected to complete payment. | **Cards (Visa, MasterCard, Zimswitch) — the only way to take them**, or when you want minimal PCI scope. | `resultUrl` + `returnUrl` |
| **Seamless** | Server-to-server. You build the checkout UI. EcoCash pushes a PIN prompt; InnBucks and Omari give the customer a code instead. | Wallets (EcoCash, InnBucks, Omari, PayGo) when you want full UX control. | `resultUrl` |

**Use both the callback and polling.** PesePay sends the callback once and never retries, so a reconciliation
job that checks unpaid orders is a required part of a correct integration, not a fallback.

---

## Webhooks (Receiving Callbacks)

PesePay POSTs to your `resultUrl` **once**, when a transaction reaches a final status. The body is the
transaction result as **plain JSON** (unlike API replies, it is not encrypted), and the `Authorization`
header carries your own integration key. The body is unsigned, so `VerifyCallbackAsync` checks the header
and then asks PesePay for the authenticated status; act on what it returns, not on the body.

```csharp
[ApiController]
[Route("api/[controller]")]
public class PesePayController(IPesePayClient pesepay, IOrders orders) : ControllerBase
{
    [HttpPost("callback")]
    public async Task<IActionResult> Callback()
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync();

        PaymentStatus status;
        try
        {
            status = (await pesepay.VerifyCallbackAsync(body, Request.Headers.Authorization)).Data!;
        }
        catch (PesePayCallbackRejectedException)
        {
            return Unauthorized();  // not from PesePay
        }
        catch (PesePayException)
        {
            return Ok();  // not a PesePay result, or the status check failed: the reconciliation job settles it
        }

        var order = await orders.FindByReferenceAsync(status.ReferenceNumber);
        if (order is null || order.IsSettled)
            return Ok();  // not ours, or already handled: never create anything from a callback

        if (status.IsPaid
            && status.AmountDetails is { } paid
            && paid.Amount >= order.Total && paid.CurrencyCode == order.Currency)
        {
            await orders.MarkPaidAsync(order);
        }
        else if (status.IsTerminal)
        {
            await orders.MarkUnpaidAsync(order);
        }

        return Ok();
    }
}
```

> **Important:**
> - **There is no retry.** If your endpoint is down or slow, that callback is lost. Run a job every few minutes
>   that calls `CheckPaymentStatusAsync` for orders still awaiting payment, and settle through the same code.
> - Make settling idempotent on `ReferenceNumber`: the callback and the job will sometimes both see a result.
> - A missing `Authorization` header is allowed (PesePay occasionally can't send one); the status check still guards it.
> - `AmountDetails.Amount` is the amount before PesePay's fee (`TransactionServiceFee`), so compare it to your order total.
> - URL-encode anything you put in `resultUrl`'s query string (`Uri.EscapeDataString`). PesePay accepts a
>   `resultUrl` containing a raw space but never calls it; there's no error, the callback just doesn't arrive.
> - For local development, use a tunnel (ngrok, dev tunnels, `cloudflared tunnel --url`) to expose a public HTTPS endpoint.
>
> See [Verifying callbacks](https://developers.pesepay.com/webhooks/verifying-callbacks/) and
> [Retries & reliability](https://developers.pesepay.com/webhooks/retries/).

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

Pass `Method` to open the hosted page straight on one method instead of the picker — this is how you take
a card payment:

```csharp
var result = await client.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(
    Amount: 25m,
    Currency: CurrencyCode.USD,
    Reason: "Order #790",
    MerchantReference: "ORDER-790",
    Method: PaymentMethodCode.Visa));  // or MasterCard, Zimswitch
```

`returnUrl` is only where the browser lands afterwards; don't mark the order paid there. Wait for the
callback or check the status.

---

## Seamless Payment

Server-to-server for wallets: EcoCash, InnBucks, Omari and PayGo. EcoCash and Omari need `PhoneNumber`;
InnBucks and PayGo need none. A successful call does **not** mean paid — the status is usually still in
progress. Wait for the callback, or poll until `IsTerminal`.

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

**EcoCash has only a minimum.** Above its ceiling ($500, or 8,000 ZiG) PesePay collects the payment in
several parts, and the customer approves one PIN prompt per part — tell them to expect that. You still see
one transaction. If any part fails, the paid parts are refunded and the transaction ends `REVERSED`; a
`FAILED` large EcoCash payment means a refund failed too, so reconcile it with PesePay support.

### Payment metadata and split payments

`Metadata` (on both request types) is a set of string key/value pairs carried on the transaction and
returned in `TransactionMetadata`. If your application has [split payments](https://developers.pesepay.com/payments/split-payments/)
set up, **every** request must carry the beneficiary's email, or PesePay refuses it:

```csharp
var request = new SeamlessPaymentRequest(
    PaymentMethodCode.EcoCash, CurrencyCode.USD, 100m, "Order #1042", "ORDER-1042",
    "customer@example.com", PhoneNumber: "0771234567",
    Metadata: new Dictionary<string, string> { ["beneficiaryMerchantEmail"] = "vendor@example.com" });
```

Under an `ADD_ON` arrangement the charged amount includes your share; reconcile your order total against
`PaymentStatus.SplitPrincipalAmount` instead of `AmountDetails.Amount`.

### Cards (Visa, MasterCard, Zimswitch)

PesePay has **no seamless card payments**: card details are entered on its hosted page, which keeps them out
of your PCI scope. Use a [redirect payment](#redirect-payment) with `Method: PaymentMethodCode.Visa` (or
`MasterCard`, `Zimswitch`). `SeamlessPaymentRequest.Card` and `CardDetails` are deprecated.

---

## Payment Method Codes

| Enum Value | USD | ZiG |
|-----------|-----|-----|
| `PaymentMethodCode.EcoCash` | PZW211 | PZW201 |
| `PaymentMethodCode.InnBucks` | PZW212 | — |
| `PaymentMethodCode.Visa` | PZW204 (redirect only) | — |
| `PaymentMethodCode.MasterCard` | PZW205 (redirect only) | — |
| `PaymentMethodCode.Zimswitch` | PZW215 (redirect only) | — |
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

Stop polling once `IsTerminal` is true. Only `IsPaid` (status `SUCCESS`) means you were paid; every other
final status is unpaid. `PENDING`, `PROCESSING` and `PARTIALLY_PAID` are still in flight. `TransactionStatuses`
has every documented status and the same checks for raw strings. `AmountDetails` carries the amount, fee,
what the customer paid and what you receive.

> **Polling guidance:** Poll every few seconds, backing off, and stop at a final status. Give unpaid orders an
> expiry in your own system rather than polling forever.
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

All failure paths throw `PesePayException` (wraps `HttpRequestException` for transport errors, thrown directly
for configuration errors). Catch `PesePayException` for all failure cases.

When PesePay rejects a request, the exception's `Message` carries PesePay's own `message` (several validation
errors arrive joined with `;`) and `StatusCode` holds the HTTP status. PesePay has no error codes beyond that,
so branch on `StatusCode` — 400 means fix the request, 401/403 check the key, 404 an unknown reference, 500 a
server or decryption failure — and log the message rather than matching on its text.

A declined or timed-out payment is **not** an exception: the call succeeds and the status says so.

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