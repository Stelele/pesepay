# PesePay for .NET API Reference

Every public type and member of the [Stelele.PesePay](https://www.nuget.org/packages/Stelele.PesePay) package.
For guides (choosing a flow, callbacks, reconciliation, testing, going live) see the
[README](https://github.com/Stelele/pesepay#readme).

## Start here

- `IPesePayClient` — every operation: initiate payments, verify callbacks, check status, list currencies and methods.
- `PesePayClient` — the implementation. Create one and reuse it, or register it with `ServiceCollectionExtensions.AddPesePay`.
- `PesePayConfiguration` — keys, environment and URLs for dependency injection.

## Namespaces

- **PesePay** — the client, its configuration and DI registration.
- **PesePay.Domain** — requests, replies, statuses, enums and exceptions.
- **PesePay.Crypto** — PesePay's payload encryption (`IPayloadCrypto`, `AesCbcPayloadCrypto`). You don't normally use it directly.

## Requests

- `RedirectPaymentRequest` — PesePay hosts the checkout page. Set `Method` to open on one method; this is how cards are taken.
- `SeamlessPaymentRequest` — server-to-server wallet payments (EcoCash, InnBucks, Omari).
- `CardDetails` — **deprecated**: PesePay has no seamless card payments.

## Replies

- `InitiateResponse` — from a redirect payment: `RedirectUrl`, `ReferenceNumber`, `PollUrl`.
- `PaymentResponse` — from a seamless payment, including the InnBucks code and the Omari OTP reference.
- `PaymentStatus` — from a status check or `VerifyCallbackAsync`: `IsPaid`, `IsTerminal`, `AmountDetails`.
- `OmariChargeResponse` — from `ChargeOmariOtpAsync`.
- `AmountDetails` — amount, fee, what the customer paid and what you receive.
- `PesePayCallback` — the plain-JSON result callback body.
- `CurrencyInfo`, `PaymentMethodInfo` — from the discovery calls, with each method's limits and required fields.

## Statuses and enums

- `TransactionStatuses` — every status as a constant, plus `IsPaid`, `IsTerminal`, `IsTerminalNotPaid` and `IsInProgress`.
- `PaymentMethodCode` — EcoCash, InnBucks, Visa, MasterCard, Zimswitch, Omari, PayGo.
- `CurrencyCode` — USD, ZiG (ZWL is deprecated).
- `EnvironmentType` — Sandbox or Production.

## Results and errors

- `PesepayResult<T>` — wraps every reply; failures are thrown, so `Data` is set whenever a call returns.
- `PesePayException` — any PesePay, transport or configuration failure; `StatusCode` holds PesePay's HTTP status.
- `PesePayCallbackRejectedException` — a callback whose `Authorization` header isn't your integration key; answer 401.
