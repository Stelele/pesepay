[![NuGet](https://img.shields.io/nuget/v/Stelele.PesePay?label=NuGet)](https://www.nuget.org/packages/Stelele.PesePay)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/Stelele/pesepay/blob/master/LICENSE)
[![Build](https://github.com/Stelele/pesepay/actions/workflows/ci.yml/badge.svg)](https://github.com/Stelele/pesepay/actions/workflows/ci.yml)

# PesePay for .NET

A .NET library for the [PesePay](https://developers.pesepay.com/) payment gateway in Zimbabwe: EcoCash,
InnBucks, Omari, PayGo and cards (Visa, MasterCard, Zimswitch), in USD and ZiG.

- **Sandbox and production.** One setting switches between them.
- **Typed API.** Enums for methods and currencies, records for every request and reply, and XML docs on every member.
- **Handles PesePay's encryption** of request and reply bodies for you.
- **Safe callbacks.** `VerifyCallbackAsync` checks the sender and confirms the result with PesePay before you act on it.
- **Live amount limits.** Seamless payments are checked against PesePay's current limits before they're sent.
- **Small footprint.** No dependencies beyond the `Microsoft.Extensions` DI and configuration packages.
- Targets .NET 8, 9 and 10.

**Contents:**
[Quick start](#quick-start) ·
[How a payment works](#how-a-payment-works) ·
[Client setup](#client-setup) ·
[Choosing a flow](#choosing-a-flow) ·
[Redirect payments](#redirect-payments) ·
[Seamless payments](#seamless-payments) ·
[Callbacks](#receiving-callbacks) ·
[Checking status](#checking-payment-status) ·
[Statuses](#transaction-statuses) ·
[Errors](#error-handling) ·
[Testing](#testing-your-integration) ·
[Going live](#going-live) ·
[Troubleshooting](#troubleshooting) ·
[API reference](https://stelele.github.io/pesepay/)

---

## Quick start

```shell
dotnet add package Stelele.PesePay
```

Get a sandbox **integration key** and **encryption key** from your application in the
[PesePay dashboard](https://developers.pesepay.com/getting-started/onboarding/), then:

```csharp
using PesePay;
using PesePay.Domain;

// Program.cs
builder.Services.AddPesePay(options =>
{
    options.IntegrationKey = builder.Configuration["PesePay:IntegrationKey"]!;
    options.EncryptionKey = builder.Configuration["PesePay:EncryptionKey"]!;
    options.Environment = EnvironmentType.Sandbox;
    options.ResultUrl = "https://example.com/pesepay/callback";  // PesePay POSTs the result here
    options.ReturnUrl = "https://example.com/orders/return";     // the customer's browser comes back here
});

// Checkout endpoint
app.MapPost("/orders/{id}/pay", async (string id, IPesePayClient pesepay, IOrders orders) =>
{
    var order = await orders.GetAsync(id);
    var payment = (await pesepay.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(
        Amount: order.Total,
        Currency: CurrencyCode.USD,
        Reason: $"Order {order.Id}",
        MerchantReference: order.Id))).Data!;

    // Keep the reference: the callback and status checks identify the payment by it.
    await orders.SetPesePayReferenceAsync(order, payment.ReferenceNumber, payment.PollUrl);
    return Results.Redirect(payment.RedirectUrl.ToString());
});
```

To mark the order paid, add a [callback endpoint](#receiving-callbacks) and a
[reconciliation job](#checking-payment-status). In the sandbox, pay with the
[test numbers and cards](#testing-your-integration).

---

## How a payment works

```
 your server                          PesePay                       customer
 ───────────                          ───────                       ────────
 1. Initiate (redirect or seamless) ─►  creates the transaction
    store ReferenceNumber + PollUrl  ◄─ ReferenceNumber, PollUrl
                                        (redirect: RedirectUrl) ──►  pays on PesePay's page,
                                                                     or approves on their phone
 2. Callback endpoint  ◄──────────────  POSTs the final result ONCE (no retries)
    VerifyCallbackAsync ─────────────►  authenticated status check
 3. Reconciliation job ──────────────►  CheckPaymentStatusAsync for orders still unpaid
 4. Settle once per ReferenceNumber: paid only if IsPaid and the amount and currency match
```

Rules that hold for every method:

- **A successful initiate call is not a payment.** It only creates the transaction. Wait for a final status.
- **Never trust the callback body or the return URL.** `VerifyCallbackAsync` and the status checks ask
  PesePay directly, so act on what they return.
- **Callbacks are sent once and never retried.** The reconciliation job is a required part of the
  integration, not a fallback.
- **Settle idempotently on `ReferenceNumber`.** The callback and the job will sometimes both see the same result.

---

## Client setup

### With dependency injection (ASP.NET Core)

```csharp
// Bind from configuration (appsettings.json, environment variables, user secrets...)
builder.Services.AddPesePay(builder.Configuration.GetSection("PesePay"));
```

```json
{
  "PesePay": {
    "IntegrationKey": "",
    "EncryptionKey": "",
    "Environment": "Sandbox",
    "ResultUrl": "https://example.com/pesepay/callback",
    "ReturnUrl": "https://example.com/orders/return"
  }
}
```

Keep the keys out of source control. Use [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets)
in development and environment variables (`PesePay__IntegrationKey`, `PesePay__EncryptionKey`) or a secrets
manager in production. `Environment` is `Sandbox` or `Production`.

Then inject `IPesePayClient`. It's registered as a singleton.

### Without dependency injection

```csharp
var client = new PesePayClient(
    integrationKey: "...",
    encryptionKey: "...",
    environment: EnvironmentType.Sandbox,
    resultUrl: "https://example.com/pesepay/callback",
    returnUrl: "https://example.com/orders/return");
```

Create one instance and reuse it. It's thread-safe and owns its `HttpClient`.

- **`resultUrl`** must be a public HTTPS address PesePay can reach. Initiating any payment without it throws `PesePayException`.
- **`returnUrl`** is required for redirect payments only.
- **URL-encode any query values** you put in `resultUrl` (`Uri.EscapeDataString`). PesePay accepts a URL with a
  raw space but never calls it, and reports no error. The callback just doesn't arrive.

---

## Choosing a flow

| Flow | What happens | Use it for |
|------|--------------|------------|
| **Redirect** | PesePay hosts the checkout page; you redirect the customer there. | **Cards** (the only way to take them), or when you want the least checkout work. Can open on one method or show the picker. |
| **Seamless** | Server to server; you build the checkout UI. | **Wallets** (EcoCash, InnBucks, Omari) when you want the customer to stay on your site. |

---

## Redirect payments

```csharp
var result = await client.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(
    Amount: 100m,
    Currency: CurrencyCode.USD,
    Reason: "Order #789",
    MerchantReference: "ORDER-789"));

// Store result.Data.ReferenceNumber and PollUrl with the order, then:
return Redirect(result.Data!.RedirectUrl.ToString());
```

Pass `Method` to open the page straight on one method instead of the picker. This is how you take a card payment:

```csharp
var result = await client.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(
    Amount: 25m,
    Currency: CurrencyCode.USD,
    Reason: "Order #790",
    MerchantReference: "ORDER-790",
    Method: PaymentMethodCode.Visa));  // or MasterCard, Zimswitch
```

`MerchantReference` is your own order reference. PesePay stores it and returns it on the transaction, but
doesn't use it to detect duplicates. Calling initiate twice creates two transactions. If a request fails
partway, check the status of the reference you already have before you initiate again.

The `returnUrl` page is only where the browser lands afterwards, so don't mark the order paid there. Show
"payment received, confirming…" and wait for the callback or a status check.

---

## Seamless payments

Server to server, for wallets. A successful call returns a transaction that is still in progress: tell the
customer what to do next, then wait for the callback or poll until `IsTerminal`.

| Method | Phone number | What the customer does |
|--------|--------------|------------------------|
| EcoCash | Required | Approves a PIN prompt on their phone |
| PayGo | Not needed | Scans a QR code with the PayGo app. ZiG only. The library doesn't return PayGo's QR, so use a [redirect](#redirect-payments) with `Method: PaymentMethodCode.PayGo`, where PesePay's page shows it |
| InnBucks | Not needed | Enters a code you show them, via `*569#` or the InnBucks app |
| Omari | Required | Reads you a code from an SMS; you submit it with `ChargeOmariOtpAsync` |

Phone numbers can be local (`0771234567`) or international (`+263771234567`).

### EcoCash

```csharp
var result = await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
    Method: PaymentMethodCode.EcoCash,
    Currency: CurrencyCode.USD,
    Amount: 10m,
    Reason: "Invoice #456",
    MerchantReference: "ORDER-456",
    Email: "customer@example.com",
    PhoneNumber: "0771234567"));

var payment = result.Data!;
// Store payment.ReferenceNumber and payment.PollUrl, then tell the customer to approve the prompt.
// payment.IsTerminal is false here: the result comes by callback or polling.
```

**Over EcoCash's limit** ($500, or 8,000 ZiG), PesePay collects the payment in several parts. The customer
approves one PIN prompt per part, so tell them to expect that. You still see a single transaction. If any
part fails, the paid parts are refunded and the transaction ends `REVERSED`. A large EcoCash payment that
ends `FAILED` means a refund failed too, so reconcile it with PesePay support.

### InnBucks: show the customer a code

InnBucks sends **no prompt**. PesePay returns a short code and a QR image. The customer dials `*569#` (or
opens the InnBucks app), chooses Pay and enters the code, or scans the QR in the app.

```csharp
var result = await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
    Method: PaymentMethodCode.InnBucks,
    Currency: CurrencyCode.USD,
    Amount: 5m,
    Reason: "Invoice #457",
    MerchantReference: "ORDER-457",
    Email: "customer@example.com"));

var code = result.Data!.InnBucksCode;          // e.g. "774080501"
var qrPng = result.Data.InnBucksQrCodePng;     // base64 PNG, or null
// <img src="data:image/png;base64,{qrPng}"> plus "Dial *569#, choose Pay, enter {code}"
```

### Omari: collect the SMS code

Omari sends **no prompt** either. Initiating makes Omari text the customer a 6-digit code, and the wallet is
only debited when you submit that code.

```csharp
var result = await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
    Method: PaymentMethodCode.Omari,
    Currency: CurrencyCode.USD,
    Amount: 5m,
    Reason: "Invoice #458",
    MerchantReference: "ORDER-458",
    Email: "customer@example.com",
    PhoneNumber: "0771234567"));

// Ask for the code in the SMS that quotes result.Data!.OmariOtpReference (e.g. "LK1V").
var charge = await client.ChargeOmariOtpAsync(result.Data!.ReferenceNumber, otpFromCustomer);
if (charge.Data is { IsPaid: true })
{
    // Paid. Settle through the same code as your callback and reconciliation job.
}
```

A wrong code ends the transaction (`DECLINED` or `AUTHORIZATION_FAILED`), so start a new payment.
`ChargeOmariOtpAsync` works in production only; the sandbox has no Omari.

### Amount limits

`InitiateSeamlessPaymentAsync` checks the amount against PesePay's current minimum and maximum for the
method, and throws `PesePayException` if it's outside them. EcoCash is checked against its minimum only.

The limits are read live from `GetPaymentMethodsAsync` and cached for an hour, because PesePay changes them
without updating its docs. For example, the live EcoCash USD minimum is $0.01, while the docs say $1. Sandbox
and production limits also differ. If the limits can't be fetched, the payment goes ahead and PesePay decides.

### Metadata and split payments

`Metadata` (on both request types) holds string key/value pairs that are stored on the transaction and
returned in `TransactionMetadata`. If your application has
[split payments](https://developers.pesepay.com/payments/split-payments/), **every** request must carry the
beneficiary's email, or PesePay refuses it:

```csharp
var request = new SeamlessPaymentRequest(
    PaymentMethodCode.EcoCash, CurrencyCode.USD, 100m, "Order #1042", "ORDER-1042",
    "customer@example.com", PhoneNumber: "0771234567",
    Metadata: new Dictionary<string, string> { ["beneficiaryMerchantEmail"] = "vendor@example.com" });
```

Under an `ADD_ON` arrangement the charged amount includes your share. Reconcile your order total against
`SplitPrincipalAmount` rather than `AmountDetails.Amount`.

### Cards

PesePay has **no seamless card payments**. Customers enter card details on PesePay's hosted page, which keeps
them out of your PCI scope. Use a [redirect payment](#redirect-payments) with `Method: PaymentMethodCode.Visa`
(or `MasterCard`, `Zimswitch`). `SeamlessPaymentRequest.Card` and `CardDetails` are deprecated.

---

## Receiving callbacks

When a transaction reaches a final status, PesePay POSTs the result to your `resultUrl` **once**, as **plain
JSON**. Unlike API replies, the callback isn't encrypted. Its `Authorization` header carries your own
integration key. The body is unsigned, so `VerifyCallbackAsync` checks the header, then asks PesePay for the
authenticated status. Act on what it returns.

```csharp
[ApiController]
[Route("pesepay")]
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

        await orders.SettleAsync(status);  // shared with the reconciliation job, see below
        return Ok();
    }
}
```

Settle in one place, used by both the callback and the reconciliation job:

```csharp
public async Task SettleAsync(PaymentStatus status)
{
    var order = await FindByPesePayReferenceAsync(status.ReferenceNumber);
    if (order is null || order.IsSettled)
        return;  // not ours, or already handled: never create anything from a callback

    if (status.IsPaid
        && status.AmountDetails is { } paid
        && paid.Amount >= order.Total
        && paid.CurrencyCode == order.Currency)
        await MarkPaidAsync(order);
    else if (status.IsTerminal)
        await MarkUnpaidAsync(order, status.TransactionStatus);
    // otherwise still in progress: leave it for the next check
}
```

- **The callback may be missing its `Authorization` header.** PesePay occasionally can't send it, so that's
  allowed. The status check still protects you.
- **`AmountDetails.Amount` is the amount before PesePay's fee** (`TransactionServiceFee`), so compare it with
  your order total.
- **Failures send callbacks too.** Only final statuses do; `PENDING` and `PROCESSING` never trigger one.
- **Develop locally behind a tunnel.** Use `cloudflared tunnel --url http://localhost:5000`, ngrok or dev
  tunnels to give PesePay a public HTTPS address.

See PesePay's [Verifying callbacks](https://developers.pesepay.com/webhooks/verifying-callbacks/) and
[Retries & reliability](https://developers.pesepay.com/webhooks/retries/).

---

## Checking payment status

```csharp
var status = (await client.CheckPaymentStatusAsync(referenceNumber)).Data!;
// or, with the PollUrl you stored:
var status = (await client.PollPaymentAsync(new Uri(storedPollUrl))).Data!;
```

Run a **reconciliation job** every few minutes. It checks each order that is still awaiting payment and
settles it through the same `SettleAsync` as the callback. Give unpaid orders an expiry in your own system, so
nothing is polled forever.

When a customer is waiting on screen, poll every few seconds, back off over time, and stop once `IsTerminal`
is true.

`AmountDetails` holds the amount, the fee (`TransactionServiceFee`), what the customer paid
(`CustomerPayableAmount`) and what you receive (`MerchantAmount`).

---

## Transaction statuses

`IsPaid`, `IsTerminal` and the `TransactionStatuses` helpers cover these. Use them instead of comparing
strings yourself.

| Status | Meaning | What to do |
|--------|---------|------------|
| `SUCCESS` | Paid | Settle the order (after the amount check) |
| `INITIATED`, `PROCESSING`, `PENDING` | In progress | Wait for the callback, or keep polling |
| `PARTIALLY_PAID` | In progress: part of a multi-part EcoCash payment is in | Keep waiting |
| `CANCELLED`, `DECLINED`, `INSUFFICIENT_FUNDS`, `AUTHORIZATION_FAILED` | The customer or their wallet didn't complete it | Mark unpaid; let them try again |
| `TIME_OUT`, `CLOSED`, `CLOSED_PERIOD_ELAPSED`, `TERMINATED` | Abandoned or expired | Mark unpaid |
| `FAILED`, `ERROR`, `SERVICE_UNAVAILABLE` | Failed at PesePay or the provider | Mark unpaid; a large EcoCash `FAILED` needs reconciling with PesePay |
| `REVERSED` | Collected, then refunded | Mark unpaid |

Each status also has a numeric `TransactionStatusCode` (for example `SUCCESS` is 304). See PesePay's
[Transaction statuses](https://developers.pesepay.com/resources/transaction-statuses/).

---

## Error handling

| Exception | When | What to do |
|-----------|------|------------|
| `PesePayException` | PesePay rejected the request, the network failed, or the client is misconfigured (missing URL, amount outside the limits, invalid phone number) | Log `Message`; branch on `StatusCode` |
| `PesePayCallbackRejectedException` | `VerifyCallbackAsync` was given the wrong `Authorization` header | Return 401 |
| `OperationCanceledException` | Your `CancellationToken` was cancelled, or the 30-second HTTP timeout elapsed (`TaskCanceledException`) | Check the status before retrying |
| `JsonException` | PesePay returned a body the library couldn't read (rare) | Log it and check the status before retrying |

When PesePay rejects a request, `Message` carries PesePay's own error text. Several validation errors arrive
joined with `;`. `StatusCode` holds the HTTP status, and PesePay has no error codes beyond it:

| `StatusCode` | Meaning |
|--------------|---------|
| 400 | Fix the request |
| 401 / 403 | Check the key, and that it matches the environment |
| 404 | Unknown reference |
| 500 | Server error, or PesePay couldn't decrypt the request (wrong encryption key) |

Log the message rather than matching on its text.

A declined or timed-out *payment* is **not** an exception: the call succeeds and the status says so.

```csharp
try
{
    var payment = (await client.InitiateRedirectPaymentAsync(request, cancellationToken)).Data!;
}
catch (PesePayException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
{
    logger.LogWarning("PesePay refused the payment: {Message}", ex.Message);
}
```

**Retries:** the library doesn't retry. Retrying a status check is always safe. Retrying an initiate is
not: if the first call reached PesePay, you get two transactions. See the note under
[Redirect payments](#redirect-payments).

`PesepayResult<T>.IsSuccess` is always true when no exception is thrown, so you can use `Data` directly.

---

## Testing your integration

### In the sandbox

The sandbox supports **USD only**, with **EcoCash, Visa and MasterCard**. PesePay's
[test credentials](https://developers.pesepay.com/testing/test-credentials/) force a result:

| Method | Use | Result |
|--------|-----|--------|
| EcoCash | `0777777777` | Success |
| EcoCash | `0770000000` | Failure |
| Visa | `4867 9600 0000 5461`, CVV `608`, any future expiry | Success |
| Visa | `4867 9650 0500 5002`, CVV `994`, any future expiry | Failure |

InnBucks, Omari, Zimswitch, PayGo and ZiG can't be tested in the sandbox. Make a small production payment
with each one you use before you rely on it.

Beyond the happy path, test:
- a failed payment;
- the same callback delivered twice;
- a payment whose callback never arrives (stop your endpoint), which your reconciliation job must still settle.

### Unit tests

Depend on `IPesePayClient` and mock it with any mocking library:

```csharp
var pesepay = Substitute.For<IPesePayClient>();
pesepay.CheckPaymentStatusAsync("REF-1", Arg.Any<CancellationToken>())
    .Returns(PesepayResult<PaymentStatus>.Ok(new PaymentStatus(
        "REF-1", new Uri("https://example.com/poll"), null, "INT-1",
        TransactionStatuses.Success, 304, "Transaction successful")
    {
        AmountDetails = new AmountDetails(10m, "USD")
    }));
```

---

## Going live

1. Switch `Environment` to `Production` and use the **production** keys. Each key works in one environment only.
2. Make sure `ResultUrl` is your public HTTPS production address, with its query values URL-encoded.
3. Check that the callback handler and the reconciliation job are both running, and that settling is idempotent.
4. Make a small real payment with every method you offer, especially those the sandbox can't test.

PesePay's [go-live checklist](https://developers.pesepay.com/getting-started/go-live-checklist/) has the full list.

---

## Troubleshooting

**The callback never arrives.**
- Is `ResultUrl` a public HTTPS address? `localhost` won't work.
- Are its query values URL-encoded? A raw space stops delivery silently.
- Does your endpoint accept POST without authentication or anti-forgery checks?

Until it's fixed, the reconciliation job still settles orders.

**401 or 403 from PesePay.** The keys don't match the environment: sandbox keys only work against the
sandbox, and live keys only against production.

**500 on every call.** The encryption key is wrong for this application.

**An amount is rejected live that worked in the sandbox.** Limits differ per environment. Call
`GetPaymentMethodsAsync` to see the live ones.

**The customer got several EcoCash prompts.** The amount was over EcoCash's single-payment limit, so PesePay
collected it in parts. See [EcoCash](#ecocash).

**The customer got no EcoCash prompt.** Check the number. The payment ends with a failure status after a few
minutes; start a new one.

---

## Payment method codes

| Enum value | USD | ZiG |
|------------|-----|-----|
| `EcoCash` | PZW211 | PZW201 |
| `InnBucks` | PZW212 | — |
| `Visa` | PZW204 (redirect only) | — |
| `MasterCard` | PZW205 (redirect only) | — |
| `Zimswitch` | PZW215 (redirect only) | — |
| `Omari` | PZW216 | — |
| `PayGo` | — | PZW210 |

`GetActiveCurrenciesAsync` and `GetPaymentMethodsAsync("USD")` list what's currently enabled, with each
method's limits and required fields. `ZWL` is deprecated; use `ZiG`.

## Cancellation and timeouts

Every method takes a `CancellationToken`. The internal `HttpClient` times out after 30 seconds; pass a token to
give up sooner.

## API reference

The [API reference](https://stelele.github.io/pesepay/) documents every type and member. The same docs appear
in your IDE.
