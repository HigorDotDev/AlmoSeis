namespace Deliverei.Modules.Ordering.Application;

/// Telefone brasileiro digitado pelo cliente (ADR-0044 item 18) → E.164. Aceita "(34) 98888-7777", "34988887777",
/// "+55 34 98888-7777" e o DDD com zero ("034…"). Celular: 11 dígitos começando por 9 depois do DDD; fixo: 10 dígitos
/// começando por 2 a 5.
internal static class BrazilianPhone
{
    public const string Message = "Informe um telefone com DDD, ex.: (34) 99999-1234.";

    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 30 || input.Any(c => !(char.IsAsciiDigit(c) || c is ' ' or '(' or ')' or '-' or '+' or '.')))
        {
            return null;
        }

        var digits = new string(input.Where(char.IsAsciiDigit).ToArray());
        if (input.TrimStart().StartsWith('+') || (digits.StartsWith("55", StringComparison.Ordinal) && digits.Length is 12 or 13))
        {
            if (!digits.StartsWith("55", StringComparison.Ordinal))
            {
                return null;
            }

            digits = digits[2..];
        }
        else if (digits.StartsWith('0') && digits.Length is 11 or 12)
        {
            digits = digits[1..];
        }

        var valid = digits.Length switch
        {
            11 => digits[2] == '9',
            10 => digits[2] is >= '2' and <= '5',
            _ => false,
        };
        return valid && digits[0] != '0' && digits[1] != '0' ? "+55" + digits : null;
    }
}
