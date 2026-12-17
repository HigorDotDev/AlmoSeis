namespace Deliverei.SharedKernel.Domain;

/// CPF e CNPJ com dígitos verificadores (ADR-0062 item 9). O CNPJ aceita o formato alfanumérico, emitido pela Receita desde
/// julho de 2026: 12 posições com números ou letras maiúsculas e 2 dígitos verificadores. Documento bem formado não prova que
/// é da pessoa.
public static class BrazilianDocument
{
    private static readonly int[] CpfWeights = [11, 10, 9, 8, 7, 6, 5, 4, 3, 2];
    private static readonly int[] CnpjWeights = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    /// Sem máscara nem espaços, com letras maiúsculas.
    public static string Normalize(string value) => value.Trim().ToUpperInvariant();

    public static bool IsValid(string? type, string? number) => number is not null && type switch
    {
        "CPF" => number.Length == 11 && number.All(char.IsAsciiDigit) && HasValidCheckDigits(number, CpfWeights),
        "CNPJ" => number.Length == 14 && number[..12].All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterUpper(c))
            && number[12..].All(char.IsAsciiDigit) && HasValidCheckDigits(number, CnpjWeights),
        _ => false,
    };

    private static bool HasValidCheckDigits(string number, int[] weights)
    {
        // "Tudo igual" fecha a conta (111.111.111-11), mas não é documento de ninguém.
        if (number.All(c => c == number[0]))
        {
            return false;
        }

        var bodyLength = number.Length - 2;
        return Digit(number[..bodyLength], weights) == number[^2] - '0'
            && Digit(number[..(bodyLength + 1)], weights) == number[^1] - '0';
    }

    /// Módulo 11. O valor de cada caractere é o código ASCII menos 48: os números valem eles mesmos e o "A" vale 17.
    private static int Digit(string body, int[] weights)
    {
        var offset = weights.Length - body.Length;
        var remainder = body.Select((c, i) => (c - '0') * weights[offset + i]).Sum() % 11;
        return remainder < 2 ? 0 : 11 - remainder;
    }
}
