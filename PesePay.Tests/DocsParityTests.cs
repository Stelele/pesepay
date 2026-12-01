using System.Net;
using System.Text;
using System.Text.Json;
using PesePay.Crypto;
using PesePay.Domain;

namespace PesePay.Tests;

/// <summary>
/// Behaviour documented at https://developers.pesepay.com/ (read 2026-11-30): EcoCash above its
/// ceiling, wallet-only seamless fields, payment metadata, amounts, statuses, plain-JSON errors
/// and the result callback.
/// </summary>
public class DocsParityTests
{
    private const string Key = "0123456789abcdef0123456789abcdef";
    private const string IntegrationKey = "integration-key-123";

    private const string UsdMethods = """
        [
          {"code":"PZW211","name":"Ecocash USD","active":true,"minimumAmount":0.01,"maximumAmount":500.0},
          {"code":"PZW212","name":"Innbucks USD","active":true,"minimumAmount":1.0,"maximumAmount":1000.0},
          {"code":"PZW216","name":"Omari USD","active":true,"minimumAmount":0.5,"maximumAmount":500.0}
        ]
        """;

    // A real check-payment result (amounts as returned live for a $0.50 EcoCash payment).
    private const string StatusReply = """
        {"referenceNumber":"20261130094944108-3826D206",
         "pollUrl":"https://api.pesepay.com/api/payments-engine/v1/payments/check-payment?referenceNumber=20261130094944108-3826D206",
         "internalReference":"",
         "transactionStatus":"SUCCESS","transactionStatusCode":304,
         "transactionStatusDescription":"Transaction was successfully completed",
         "amountDetails":{"amount":0.5,"currencyCode":"USD","defaultCurrencyAmount":0.5,"defaultCurrencyCode":"USD",
                          "transactionServiceFee":0.01,"customerPayableAmount":0.5,"totalTransactionAmount":0.5,
                          "merchantAmount":0.49,"formattedMerchantAmount":"0.49"},
         "transactionMetadata":{},"splits":[]}
        """;

    // The callback example from https://developers.pesepay.com/webhooks/result-callback/.
    private const string CallbackBody = """
        {"referenceNumber":"20260901103214123-A1B2C3D4","dateOfTransaction":"2026-09-01T10:32:14.000+00:00",
         "applicationId":1234,"applicationName":"Your Application",
         "amountDetails":{"amount":10.0,"currencyCode":"USD","defaultCurrencyAmount":10.0,"defaultCurrencyCode":"USD",
                          "transactionServiceFee":0.3,"customerPayableAmount":10.3,"totalTransactionAmount":10.3,"merchantAmount":10.0},
         "reasonForPayment":"Order #1042","transactionStatus":"SUCCESS","transactionStatusCode":304,
         "transactionStatusDescription":"Transaction was successfully completed",
         "resultUrl":"https://example.com/payments/result","returnUrl":"https://example.com/payments/return",
         "pollUrl":"https://api.pesepay.com/api/payments-engine/v1/payments/check-payment?referenceNumber=20260901103214123-A1B2C3D4",
         "transactionMetadata":{},"splits":[]}
        """;

    private static (PesePayClient Client, Handler Handler) NewClient()
    {
        var crypto = new AesCbcPayloadCrypto(Key);
        var handler = new Handler(crypto);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com/") };
        var client = new PesePayClient(crypto, http, EnvironmentType.Production,
            resultUrl: "https://example.com/result", returnUrl: "https://example.com/return",
            integrationKey: IntegrationKey);
        return (client, handler);
    }

    private static SeamlessPaymentRequest Wallet(
        PaymentMethodCode method, decimal amount, string? phone = "0771234567",
        IReadOnlyDictionary<string, string>? metadata = null) =>
        new(method, CurrencyCode.USD, amount, "Test", "ORDER-1", "a@example.com", "Test", phone, Metadata: metadata);

    private static JsonElement Sent(string? decrypted) => JsonDocument.Parse(decrypted!).RootElement;

    [Fact]
    public async Task EcoCash_Above_Its_Ceiling_Goes_Through()
    {
        var (client, handler) = NewClient();

        await client.InitiateSeamlessPaymentAsync(Wallet(PaymentMethodCode.EcoCash, 1200m));

        Assert.Equal(1, handler.PaymentCalls);
    }

    [Fact]
    public async Task EcoCash_Below_Its_Minimum_Is_Refused()
    {
        var (client, handler) = NewClient();

        var ex = await Assert.ThrowsAsync<PesePayException>(
            () => client.InitiateSeamlessPaymentAsync(Wallet(PaymentMethodCode.EcoCash, 0.001m)));

        Assert.Contains("at least 0.01", ex.Message);
        Assert.Equal(0, handler.PaymentCalls);
    }

    [Fact]
    public async Task Other_Methods_Keep_Their_Ceiling()
    {
        var (client, _) = NewClient();

        await Assert.ThrowsAsync<PesePayException>(
            () => client.InitiateSeamlessPaymentAsync(Wallet(PaymentMethodCode.Omari, 501m)));
    }

    [Theory]
    [InlineData(PaymentMethodCode.InnBucks)]
    [InlineData(PaymentMethodCode.PayGo)]
    public async Task Code_Wallets_Need_No_Phone_And_Send_Empty_Fields(PaymentMethodCode method)
    {
        var (client, handler) = NewClient();
        var currency = method == PaymentMethodCode.PayGo ? CurrencyCode.ZiG : CurrencyCode.USD;

        await client.InitiateSeamlessPaymentAsync(new SeamlessPaymentRequest(
            method, currency, 5m, "Test", "ORDER-1", "a@example.com"));

        var fields = Sent(handler.LastPayment).GetProperty("paymentMethodRequiredFields");
        Assert.Equal(JsonValueKind.Object, fields.ValueKind);
        Assert.Empty(fields.EnumerateObject());
    }

    [Fact]
    public async Task EcoCash_Without_A_Phone_Is_Refused()
    {
        var (client, _) = NewClient();

        var ex = await Assert.ThrowsAsync<PesePayException>(
            () => client.InitiateSeamlessPaymentAsync(Wallet(PaymentMethodCode.EcoCash, 1m, phone: null)));

        Assert.Contains("PhoneNumber", ex.Message);
    }

    [Fact]
    public async Task Seamless_Metadata_Is_Sent_As_PaymentMetadata()
    {
        var (client, handler) = NewClient();
        var metadata = new Dictionary<string, string> { ["beneficiaryMerchantEmail"] = "vendor@example.com" };

        await client.InitiateSeamlessPaymentAsync(Wallet(PaymentMethodCode.EcoCash, 1m, metadata: metadata));

        Assert.Equal("vendor@example.com",
            Sent(handler.LastPayment).GetProperty("paymentMetadata").GetProperty("beneficiaryMerchantEmail").GetString());
    }

    [Fact]
    public async Task Seamless_Without_Metadata_Sends_None()
    {
        var (client, handler) = NewClient();

        await client.InitiateSeamlessPaymentAsync(Wallet(PaymentMethodCode.EcoCash, 1m));

        Assert.False(Sent(handler.LastPayment).TryGetProperty("paymentMetadata", out _));
    }

    [Fact]
    public async Task Redirect_Can_Preselect_A_Method_And_Carry_Metadata()
    {
        var (client, handler) = NewClient();

        await client.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(
            10m, CurrencyCode.USD, "Order", "ORDER-1", PaymentMethodCode.Visa,
            new Dictionary<string, string> { ["orderId"] = "1042" }));

        var sent = Sent(handler.LastInitiate);
        Assert.Equal("PZW204", sent.GetProperty("paymentMethodCode").GetString());
        Assert.Equal("1042", sent.GetProperty("paymentMetadata").GetProperty("orderId").GetString());
    }

    [Fact]
    public async Task Redirect_Without_A_Method_Shows_The_Picker()
    {
        var (client, handler) = NewClient();

        await client.InitiateRedirectPaymentAsync(new RedirectPaymentRequest(10m, CurrencyCode.USD, "Order"));

        Assert.False(Sent(handler.LastInitiate).TryGetProperty("paymentMethodCode", out _));
    }

    [Fact]
    public async Task Status_Carries_Amounts_And_Is_Terminal()
    {
        var (client, _) = NewClient();

        var status = (await client.CheckPaymentStatusAsync("20261130094944108-3826D206")).Data!;

        Assert.True(status.IsPaid);
        Assert.True(status.IsTerminal);
        Assert.NotNull(status.AmountDetails);
        Assert.Equal(0.5m, status.AmountDetails.Amount);
        Assert.Equal("USD", status.AmountDetails.CurrencyCode);
        Assert.Equal(0.01m, status.AmountDetails.TransactionServiceFee);
        Assert.Equal(0.49m, status.AmountDetails.MerchantAmount);
        Assert.Null(status.SplitPrincipalAmount);
    }

    [Fact]
    public void Split_Principal_Amount_Is_Read_From_Metadata()
    {
        var json = StatusReply.Replace("\"transactionMetadata\":{}",
            "\"transactionMetadata\":{\"splitAmountMode\":\"ADD_ON\",\"splitPrincipalAmount\":\"100.00\"}");

        var status = JsonSerializer.Deserialize<PaymentStatus>(json,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;

        Assert.Equal(100.00m, status.SplitPrincipalAmount);
    }

    [Theory]
    [InlineData("SUCCESS", true, true)]
    [InlineData("FAILED", true, false)]
    [InlineData("CLOSED_PERIOD_ELAPSED", true, false)]
    [InlineData("REVERSED", true, false)]
    [InlineData("INITIATED", false, false)]
    [InlineData("PENDING", false, false)]
    [InlineData("PARTIALLY_PAID", false, false)]
    [InlineData("SOMETHING_NEW", false, false)]
    [InlineData(null, false, false)]
    public void Statuses_Classify_As_Documented(string? status, bool terminal, bool paid)
    {
        Assert.Equal(terminal, TransactionStatuses.IsTerminal(status));
        Assert.Equal(paid, TransactionStatuses.IsPaid(status));
    }

    [Fact]
    public async Task Pesepay_Error_Message_And_Status_Are_Kept()
    {
        var (client, handler) = NewClient();
        handler.ErrorStatus = HttpStatusCode.BadRequest;
        handler.ErrorBody = """
            {"timestamp":"2026-09-01T10:32:14.000+00:00","message":"Invalid Ecocash phone number supplied","description":null,"status":"400"}
            """;

        var ex = await Assert.ThrowsAsync<PesePayException>(
            () => client.InitiateSeamlessPaymentAsync(Wallet(PaymentMethodCode.EcoCash, 1m)));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("Invalid Ecocash phone number supplied", ex.Message);
        Assert.DoesNotContain("timestamp", ex.Message);
    }

    [Fact]
    public async Task Non_Json_Error_Body_Is_Shown_Raw()
    {
        var (client, handler) = NewClient();
        handler.ErrorStatus = HttpStatusCode.BadGateway;
        handler.ErrorBody = "<html>bad gateway</html>";

        var ex = await Assert.ThrowsAsync<PesePayException>(
            () => client.CheckPaymentStatusAsync("REF"));

        Assert.Equal(HttpStatusCode.BadGateway, ex.StatusCode);
        Assert.Contains("<html>bad gateway</html>", ex.Message);
    }

    [Fact]
    public void Callback_Parses_The_Documented_Body()
    {
        var callback = PesePayCallback.Parse(CallbackBody);

        Assert.Equal("20260901103214123-A1B2C3D4", callback.ReferenceNumber);
        Assert.Equal("SUCCESS", callback.TransactionStatus);
        Assert.Equal(10.0m, callback.AmountDetails!.Amount);
        Assert.Equal(0.3m, callback.AmountDetails.TransactionServiceFee);
        Assert.Equal(1234, callback.ApplicationId);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"payload":"abc"}""")]
    public void Callback_Without_A_Reference_Is_Refused(string body)
    {
        Assert.Throws<PesePayException>(() => PesePayCallback.Parse(body));
    }

    [Fact]
    public async Task Verify_Callback_Confirms_With_Check_Payment()
    {
        var (client, handler) = NewClient();

        var result = await client.VerifyCallbackAsync(CallbackBody, IntegrationKey);

        Assert.True(result.Data!.IsPaid);
        Assert.Equal("20260901103214123-A1B2C3D4", handler.LastCheckedReference);
    }

    [Fact]
    public async Task Verify_Callback_Allows_A_Missing_Header()
    {
        var (client, handler) = NewClient();

        await client.VerifyCallbackAsync(CallbackBody, null);

        Assert.Equal("20260901103214123-A1B2C3D4", handler.LastCheckedReference);
    }

    [Fact]
    public async Task Verify_Callback_Refuses_A_Wrong_Key_Without_Calling_Pesepay()
    {
        var (client, handler) = NewClient();

        await Assert.ThrowsAsync<PesePayCallbackRejectedException>(() => client.VerifyCallbackAsync(CallbackBody, "forged"));

        Assert.Null(handler.LastCheckedReference);
    }

    [Fact]
    public async Task Verify_Callback_Without_An_Integration_Key_Fails_Instead_Of_Accepting_Any_Header()
    {
        var crypto = new AesCbcPayloadCrypto(Key);
        var handler = new Handler(crypto);
        var client = new PesePayClient(crypto, new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com/") });

        var ex = await Assert.ThrowsAsync<PesePayException>(() => client.VerifyCallbackAsync(CallbackBody, "anything"));

        Assert.IsNotType<PesePayCallbackRejectedException>(ex);
        Assert.Null(handler.LastCheckedReference);
    }

    private sealed class Handler(IPayloadCrypto crypto) : HttpMessageHandler
    {
        public int PaymentCalls { get; private set; }
        public string? LastPayment { get; private set; }
        public string? LastInitiate { get; private set; }
        public string? LastCheckedReference { get; private set; }
        public HttpStatusCode? ErrorStatus { get; set; }
        public string ErrorBody { get; set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.Contains("payment-methods/for-currency"))
                return Reply(HttpStatusCode.OK, UsdMethods);

            if (ErrorStatus is { } status)
                return Reply(status, ErrorBody);

            if (uri.AbsolutePath.Contains("make-payment"))
            {
                PaymentCalls++;
                LastPayment = await Decrypt(request, cancellationToken);
                return Encrypted(StatusReply.Replace("SUCCESS", "PENDING"));
            }

            if (uri.AbsolutePath.Contains("payments/initiate"))
            {
                LastInitiate = await Decrypt(request, cancellationToken);
                return Encrypted("""
                    {"referenceNumber":"R1","pollUrl":"https://p.example.com/R1","redirectUrl":"https://r.example.com/R1",
                     "internalReference":"","transactionStatus":"INITIATED","transactionStatusCode":301,
                     "transactionStatusDescription":"Initiated"}
                    """);
            }

            if (uri.AbsolutePath.Contains("check-payment"))
            {
                LastCheckedReference = Uri.UnescapeDataString(uri.Query.Split("referenceNumber=")[1]);
                return Encrypted(StatusReply);
            }

            return Reply(HttpStatusCode.NotFound, "{}");
        }

        private async Task<string> Decrypt(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            using var envelope = JsonDocument.Parse(body);
            return crypto.Decrypt(envelope.RootElement.GetProperty("payload").GetString()!);
        }

        private HttpResponseMessage Encrypted(string json) =>
            Reply(HttpStatusCode.OK, JsonSerializer.Serialize(new { payload = crypto.Encrypt(json) }));

        private static HttpResponseMessage Reply(HttpStatusCode status, string content) =>
            new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }
}
