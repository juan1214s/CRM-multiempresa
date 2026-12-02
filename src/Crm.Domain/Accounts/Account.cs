namespace Crm.Domain;

public sealed class Account : AggregateRoot
{
    public const int NameMaxLength = 200;
    public const string DefaultCurrency = "USD";

    private Account() { }

    public string Name { get; private set; } = null!;
    public string Currency { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }

    public static Account Create(string name, string? currency = null)
    {
        return new Account
        {
            Name = Text.Required(name, "name", NameMaxLength),
            Currency = NormalizeCurrency(currency),
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    private static string NormalizeCurrency(string? currency)
    {
        if (string.IsNullOrWhiteSpace(currency))
            return DefaultCurrency;

        var code = currency.Trim().ToUpperInvariant();
        if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper))
            throw new DomainException("La moneda debe ser un código ISO 4217 de 3 letras (por ejemplo USD).");
        return code;
    }
}
