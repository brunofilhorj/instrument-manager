namespace InstrumentManager.Sources;

public sealed record NormalizedIssuer(string? Cnpj, string? Name, string? Code, string? Country)
{
    public static NormalizedIssuer? Create(string? cnpj, string? name, string? code, string? country)
    {
        if (cnpj is null && name is null && code is null && country is null)
            return null;

        return new NormalizedIssuer(cnpj, name, code, country);
    }
}
