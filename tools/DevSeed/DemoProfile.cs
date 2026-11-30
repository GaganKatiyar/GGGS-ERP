using System.Security.Cryptography;
using System.Text.Json;

namespace Gggs.DevSeed;

/// <summary>
/// Who the seeded company is. The default is the development company (Acme, under tenant <c>gggs</c>),
/// exactly as before; <c>--demo</c> switches to the customer-facing demonstration company.
/// </summary>
internal sealed record DemoProfile(
    string TenantName,
    string CompanyCode,
    string CompanyName,
    string LegalName,
    string SisterCostCenterCode,
    string SisterCostCenterName,
    string EmailDomain,
    bool IsCustomerDemo)
{
    public static readonly DemoProfile Development = new(
        "GGGS Technologies", "ACME-IN", "Acme Technologies India", "Acme Technologies India Private Limited",
        "ACME-PNQ", "Acme Infotech", "acme.example", IsCustomerDemo: false);

    /// <summary>
    /// The demonstration company shown to prospective customers: an Indian IT services company, so every
    /// module (people, payroll, projects, billing) has a natural story. Addresses use the reserved
    /// <c>.example</c> domain, so nothing can ever be mailed to a real person.
    /// </summary>
    public static readonly DemoProfile CustomerDemo = new(
        "Demo Technologies Pvt. Ltd.", "DEMOTECH", "Demo Technologies", "Demo Technologies Private Limited",
        "DEMOTECH-PNQ", "Demo Technologies (Pune)", "demotech.example", IsCustomerDemo: true);

    public static DemoProfile Current { get; set; } = Development;

    public string Email(string localPart) => $"{localPart}@{EmailDomain}";
}

/// <summary>
/// The demo accounts' sign-in details, held by the operator in a git-ignored file
/// (<c>.local/demo/credentials.json</c>, or <c>GGGS_DEMO_CREDENTIALS</c>). Created with random passwords the
/// first time; edit it to choose your own, then reset the demo. Passwords never appear in the
/// documentation, the console output or the repository.
/// </summary>
internal sealed class DemoCredentials
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string TenantCode { get; set; } = "demo001";

    /// <summary>The full tenant administrator, for the operator only: never shared with customers.</summary>
    public DemoAccount Operator { get; set; } = new();

    public List<DemoAccount> Personas { get; set; } = [];

    public static string DefaultPath =>
        Environment.GetEnvironmentVariable("GGGS_DEMO_CREDENTIALS") ?? Path.GetFullPath(Path.Combine(".local", "demo", "credentials.json"));

    public DemoAccount Persona(string key) =>
        Personas.FirstOrDefault(persona => persona.Key == key) ?? throw new InvalidOperationException($"The credentials file has no '{key}' persona.");

    public static DemoCredentials LoadOrCreate(string path, string tenantCode)
    {
        DemoCredentials credentials = File.Exists(path)
            ? JsonSerializer.Deserialize<DemoCredentials>(File.ReadAllText(path), Json) ?? new DemoCredentials()
            : new DemoCredentials { TenantCode = tenantCode };

        bool changed = !File.Exists(path);
        if (string.IsNullOrWhiteSpace(credentials.Operator.Email))
        {
            credentials.Operator = new DemoAccount { Key = "operator", Email = DemoProfile.CustomerDemo.Email("operator"), Password = NewPassword() };
            changed = true;
        }

        foreach (DemoPersonas.Definition definition in DemoPersonas.All)
        {
            if (credentials.Personas.All(persona => persona.Key != definition.Key))
            {
                credentials.Personas.Add(new DemoAccount { Key = definition.Key, Email = DemoProfile.CustomerDemo.Email(definition.LocalPart), Password = NewPassword() });
                changed = true;
            }
        }

        foreach (DemoAccount account in credentials.Personas.Append(credentials.Operator))
        {
            if (account.Password.Length < 12)
            {
                throw new InvalidOperationException($"The password for '{account.Key}' in {path} is shorter than the 12 characters the password policy requires.");
            }
        }

        if (changed)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(credentials, Json));
            Console.WriteLine($"Demo credentials written to {path} (git-ignored; keep it private).");
        }

        return credentials;
    }

    /// <summary>Sixteen characters from an unambiguous alphabet, with each character class present.</summary>
    private static string NewPassword()
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ", lower = "abcdefghijkmnopqrstuvwxyz", digits = "23456789", symbols = "!@#$%*-_";
        string all = upper + lower + digits + symbols;
        char[] chars = new char[16];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
        chars[3] = symbols[RandomNumberGenerator.GetInt32(symbols.Length)];
        for (int i = 4; i < chars.Length; i++)
        {
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        }

        RandomNumberGenerator.Shuffle(chars.AsSpan());
        return new string(chars);
    }
}

internal sealed class DemoAccount
{
    public string Key { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}
