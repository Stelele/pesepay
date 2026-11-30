using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PesePay.Crypto;
using PesePay.Domain;

namespace PesePay.Tests;

/// <summary>
/// InnBucks and Omari have no approval prompt on the customer's phone. Reply shapes below are
/// copied from live make-payment responses (2026-11-30).
/// </summary>
public class CodeMethodTests
{
    private const string Key = "0123456789abcdef0123456789abcdef";

    private const string InnBucksMetadata =
        """{"qrCode":"iVBORw0KGgoAAAANSUhEUg==","code":"774080501"}""";

    private const string OmariMetadata = """{"otpReference":"LK1V"}""";

    // Live limits from GET v1/payment-methods/for-currency?currencyCode=USD.
    private const string UsdMethods = """
        [
          {"code":"PZW211","name":"Ecocash USD","active":true,"minimumAmount":0.01,"maximumAmount":500.0},
          {"code":"PZW212","name":"Innbucks USD","active":true,"minimumAmount":1.0,"maximumAmount":1000.0},
          {"code":"PZW216","name":"Omari USD","active":true,"minimumAmount":0.5,"maximumAmount":500.0}
        ]
        """;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private static string PaymentReply(string status = "PENDING", string? metadataJson = null)
    {
        var metadata = metadataJson is null ? "" : $""","transactionMetadata":{metadataJson}""";
        return $$"""
            {"referenceNumber":"20261130190634924-508AC3B4",
             "pollUrl":"https://api.pesepay.com/api/payments-engine/v1/payments/check-payment?referenceNumber=x",
             "internalReference":"",
             "transactionStatus":"{{status}}","transactionStatusCode":303,
             "transactionStatusDescription":"Transaction is Pending processing"{{metadata}}}
            """;
    }

    private static (PesePayClient Client, RoutingHandler Handler) NewClient(
        EnvironmentType environment = EnvironmentType.Production, string? methods = UsdMethods)
    {
        var crypto = new AesCbcPayloadCrypto(Key);
        var handler = new RoutingHandler(crypto);
        if (methods is not null)
            handler.Methods = methods;
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.com/") };
        var client = new PesePayClient(crypto, http, environment, resultUrl: "https://example.com/result");
        return (client, handler);
    }

    private static SeamlessPaymentRequest Request(PaymentMethodCode method, decimal amount, string phone = "0771234567") =>
        new(method, CurrencyCode.USD, amount, "Test", "ORDER-1", "a@example.com", "Test", phone);

    [Fact]
    public void PaymentResponse_Exposes_InnBucks_Code_And_Qr()
    {
        var response = JsonSerializer.Deserialize<PaymentResponse>(PaymentReply(metadataJson: InnBucksMetadata), Json)!;

        Assert.Equal("774080501", response.InnBucksCode);
        Assert.Equal("iVBORw0KGgoAAAANSUhEUg==", response.InnBucksQrCodePng);
        Assert.Null(response.OmariOtpReference);
    }

    [Fact]
    public void PaymentStatus_Exposes_Omari_Reference()
    {
        var status = JsonSerializer.Deserialize<PaymentStatus>(PaymentReply(metadataJson: OmariMetadata), Json)!;

        Assert.Equal("LK1V", status.OmariOtpReference);
        Assert.Null(status.InnBucksCode);
    }

    [Fact]
    public void Missing_Metadata_Gives_Nulls()
    {
        var response = JsonSerializer.Deserialize<PaymentResponse>(PaymentReply(), Json)!;

        Assert.Null(response.TransactionMetadata);
        Assert.Null(response.InnBucksCode);
        Assert.Null(response.InnBucksQrCodePng);
        Assert.Null(response.OmariOtpReference);
    }

    [Fact]
    public void Non_Base64_Qr_Is_Dropped()
    {
        var response = JsonSerializer.Deserialize<PaymentResponse>(
            PaymentReply(metadataJson: """{"code":"1","qrCode":"\"><script>x</script>"}"""), Json)!;

        Assert.Equal("1", response.InnBucksCode);
        Assert.Null(response.InnBucksQrCodePng);
    }

    [Theory]
    [InlineData("0771234567")]
    [InlineData("771234567")]
    [InlineData("+263 77 123 4567")]
    [InlineData("00263771234567")]
    [InlineData("263771234567")]
    public void Omari_Numbers_Become_International(string raw)
    {
        Assert.Equal("263771234567", PesePayClient.ToOmariMsisdn(raw));
    }

    [Theory]
    [InlineData("2771234567")]
    [InlineData("07712345678")]
    [InlineData("441234567890")]
    [InlineData("0242123456")]
    public void Unrecognised_Omari_Numbers_Throw(string raw)
    {
        Assert.Throws<PesePayException>(() => PesePayClient.ToOmariMsisdn(raw));
    }

    [Fact]
    public async Task Omari_Payment_Sends_International_Number()
    {
        var (client, handler) = NewClient();
        handler.Payment = PaymentReply(metadataJson: OmariMetadata);

        var result = await client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.Omari, 1m));

        Assert.Equal("LK1V", result.Data!.OmariOtpReference);
        using var sent = JsonDocument.Parse(handler.LastDecryptedPayment!);
        Assert.Equal("PZW216", sent.RootElement.GetProperty("paymentMethodCode").GetString());
        Assert.Equal("263771234567",
            sent.RootElement.GetProperty("paymentMethodRequiredFields").GetProperty("customerPhoneNumber").GetString());
    }

    [Fact]
    public async Task EcoCash_Number_Is_Sent_As_Typed()
    {
        var (client, handler) = NewClient();
        handler.Payment = PaymentReply();

        await client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.EcoCash, 0.5m));

        using var sent = JsonDocument.Parse(handler.LastDecryptedPayment!);
        Assert.Equal("0771234567",
            sent.RootElement.GetProperty("paymentMethodRequiredFields").GetProperty("customerPhoneNumber").GetString());
    }

    [Fact]
    public async Task Amount_Below_Live_Minimum_Is_Refused_Before_Payment()
    {
        var (client, handler) = NewClient();
        handler.Payment = PaymentReply();

        var ex = await Assert.ThrowsAsync<PesePayException>(
            () => client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.InnBucks, 0.5m)));

        Assert.Contains("between 1.00 and 1000.00 USD", ex.Message);
        Assert.Equal(0, handler.PaymentCalls);
    }

    [Fact]
    public async Task Amount_Above_Live_Maximum_Is_Refused()
    {
        var (client, _) = NewClient();

        await Assert.ThrowsAsync<PesePayException>(
            () => client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.Omari, 501m)));
    }

    [Fact]
    public async Task Limits_Come_From_The_Api_Not_The_Docs()
    {
        // PesePay's docs say EcoCash USD starts at $1; the live API allows $0.01.
        var (client, handler) = NewClient();
        handler.Payment = PaymentReply();

        var result = await client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.EcoCash, 0.5m));

        Assert.True(result.IsSuccess);
        Assert.Equal(1, handler.PaymentCalls);
    }

    [Fact]
    public async Task Limits_Are_Cached()
    {
        var (client, handler) = NewClient();
        handler.Payment = PaymentReply();

        await client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.EcoCash, 1m));
        await client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.EcoCash, 2m));

        Assert.Equal(1, handler.MethodsCalls);
    }

    [Fact]
    public async Task Payment_Goes_Ahead_When_Limits_Unavailable()
    {
        var (client, handler) = NewClient(methods: null);
        handler.MethodsStatus = HttpStatusCode.InternalServerError;
        handler.Payment = PaymentReply();

        var result = await client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.InnBucks, 0.5m));
        await client.InitiateSeamlessPaymentAsync(Request(PaymentMethodCode.InnBucks, 0.5m));

        Assert.True(result.IsSuccess);
        // The failure is remembered, not retried before every payment.
        Assert.Equal(1, handler.MethodsCalls);
    }

    [Fact]
    public async Task ChargeOmariOtp_Posts_Code_And_Reference()
    {
        var (client, handler) = NewClient();
        handler.Charge = """{"referenceNumber":"REF-1","transactionStatus":"SUCCESS","paymentProviderMessage":"OK"}""";

        var result = await client.ChargeOmariOtpAsync("REF-1", " 123456 ");

        Assert.True(result.Data!.IsPaid);
        Assert.Equal(new Uri(PesePayClient.OmariChargeUrl), handler.LastChargeUri);
        using var sent = JsonDocument.Parse(handler.LastChargeBody!);
        Assert.Equal("123456", sent.RootElement.GetProperty("otp").GetString());
        Assert.Equal("REF-1", sent.RootElement.GetProperty("referenceNumber").GetString());
    }

    [Fact]
    public async Task ChargeOmariOtp_Returns_A_Declined_Code_From_A_4xx()
    {
        var (client, handler) = NewClient();
        handler.ChargeStatus = HttpStatusCode.BadRequest;
        handler.Charge = """{"referenceNumber":"REF-1","transactionStatus":"DECLINED","paymentProviderMessage":"Invalid OTP"}""";

        var result = await client.ChargeOmariOtpAsync("REF-1", "654321");

        Assert.False(result.Data!.IsPaid);
        Assert.Equal("DECLINED", result.Data.TransactionStatus);
        Assert.Equal("Invalid OTP", result.Data.PaymentProviderMessage);
    }

    [Fact]
    public async Task ChargeOmariOtp_Throws_On_A_2xx_Without_Status()
    {
        var (client, handler) = NewClient();
        handler.Charge = "{}";

        await Assert.ThrowsAsync<PesePayException>(() => client.ChargeOmariOtpAsync("REF-1", "123456"));
    }

    [Fact]
    public async Task ChargeOmariOtp_Throws_On_Unreadable_Error()
    {
        var (client, handler) = NewClient();
        handler.ChargeStatus = HttpStatusCode.BadGateway;
        handler.Charge = "<html>Bad gateway</html>";

        await Assert.ThrowsAsync<PesePayException>(() => client.ChargeOmariOtpAsync("REF-1", "123456"));
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public async Task ChargeOmariOtp_Rejects_Malformed_Code_Without_Calling(string otp)
    {
        var (client, handler) = NewClient();

        await Assert.ThrowsAsync<PesePayException>(() => client.ChargeOmariOtpAsync("REF-1", otp));
        Assert.Null(handler.LastChargeUri);
    }

    [Fact]
    public async Task ChargeOmariOtp_Refused_In_Sandbox()
    {
        var (client, handler) = NewClient(EnvironmentType.Sandbox);

        var ex = await Assert.ThrowsAsync<PesePayException>(() => client.ChargeOmariOtpAsync("REF-1", "123456"));
        Assert.Contains("sandbox", ex.Message);
        Assert.Null(handler.LastChargeUri);
    }

    /// <summary>Answers the payment-methods, make-payment and Omari charge endpoints separately.</summary>
    private sealed class RoutingHandler(IPayloadCrypto crypto) : HttpMessageHandler
    {
        public string Methods { get; set; } = "[]";
        public HttpStatusCode MethodsStatus { get; set; } = HttpStatusCode.OK;
        public string Payment { get; set; } = "{}";
        public string Charge { get; set; } = "{}";
        public HttpStatusCode ChargeStatus { get; set; } = HttpStatusCode.OK;

        public int MethodsCalls { get; private set; }
        public int PaymentCalls { get; private set; }
        public string? LastDecryptedPayment { get; private set; }
        public Uri? LastChargeUri { get; private set; }
        public string? LastChargeBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath.Contains("payment-methods/for-currency"))
            {
                MethodsCalls++;
                return Reply(MethodsStatus, Methods);
            }

            if (uri.AbsolutePath.Contains("make-payment"))
            {
                PaymentCalls++;
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                using var envelope = JsonDocument.Parse(body);
                LastDecryptedPayment = crypto.Decrypt(envelope.RootElement.GetProperty("payload").GetString()!);
                return Reply(HttpStatusCode.OK, JsonSerializer.Serialize(new { payload = crypto.Encrypt(Payment) }));
            }

            if (uri.AbsolutePath.Contains("omari/v1/payments/charge"))
            {
                LastChargeUri = uri;
                LastChargeBody = await request.Content!.ReadAsStringAsync(cancellationToken);
                return Reply(ChargeStatus, Charge);
            }

            return Reply(HttpStatusCode.NotFound, "{}");
        }

        private static HttpResponseMessage Reply(HttpStatusCode status, string content) =>
            new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };
    }
}
