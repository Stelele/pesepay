using System.Text.Json.Serialization;

namespace PesePay.Domain;

/// <summary>
/// The payment methods this library can send. Each maps to a PesePay method code per currency;
/// see the README's payment method codes table.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PaymentMethodCode
{
    /// <summary>EcoCash wallet: a PIN prompt on the customer's phone. USD and ZiG.</summary>
    EcoCash,

    /// <summary>InnBucks wallet: the customer redeems a code via *569# or the InnBucks app. USD only.</summary>
    InnBucks,

    /// <summary>Visa card. Redirect payments only.</summary>
    Visa,

    /// <summary>MasterCard card. Redirect payments only.</summary>
    MasterCard,

    /// <summary>Zimswitch card. Redirect payments only.</summary>
    Zimswitch,

    /// <summary>Omari wallet: the customer receives an SMS code, charged with
    /// <see cref="IPesePayClient.ChargeOmariOtpAsync"/>.</summary>
    Omari,

    /// <summary>PayGo wallet.</summary>
    PayGo,
}
