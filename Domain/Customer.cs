namespace PesePay.Domain;

/// <summary>
/// Customer information for a payment. At least an email address or phone number must be provided.
/// </summary>
public record Customer
{
    /// <summary>Customer email address.</summary>
    public string? Email { get; }

    /// <summary>Customer phone number.</summary>
    public string? PhoneNumber { get; }

    /// <summary>Customer name (optional).</summary>
    public string? Name { get; }

    /// <summary>
    /// Creates a new customer. Either email or phone number must be provided.
    /// </summary>
    /// <param name="email">Customer email address.</param>
    /// <param name="phoneNumber">Customer phone number.</param>
    /// <param name="name">Customer name (optional).</param>
    /// <exception cref="PesePayException">Both <paramref name="email"/> and
    /// <paramref name="phoneNumber"/> are null or empty.</exception>
    public Customer(string? email, string? phoneNumber, string? name)
    {
        if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(phoneNumber))
            throw new PesePayException("Customer details should have an email and/or phone number.");

        Email = email;
        PhoneNumber = phoneNumber;
        Name = name;
    }
}
