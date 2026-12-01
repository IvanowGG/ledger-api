namespace Ledger.Api.Endpoints;

/// <summary>Minimal RFC 4180 CSV helpers.</summary>
internal static class Csv
{
    private static readonly char[] SpecialCharacters = [',', '"', '\n', '\r'];

    /// <summary>
    /// Quotes a field when needed and neutralises spreadsheet formula injection
    /// (values starting with =, +, - or @ are prefixed with an apostrophe).
    /// </summary>
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }
        if (value[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }
        return value.IndexOfAny(SpecialCharacters) >= 0
            ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : value;
    }
}
