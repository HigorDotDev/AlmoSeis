using System.Text.RegularExpressions;

namespace Deliverei.SharedKernel.Domain;

/// CEP: 8 dígitos, com ou sem hífen na entrada; gravado e devolvido só com os dígitos (ADR-0066).
public static partial class ZipCode
{
    public const string RequiredMessage = "Informe o CEP com 8 dígitos.";

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value.Trim());

    /// Só os dígitos; vazio → nulo.
    public static string? Normalize(string? value)
    {
        var digits = value is null ? string.Empty : new string(value.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    [GeneratedRegex("^[0-9]{5}-?[0-9]{3}$")]
    private static partial Regex Pattern();
}
