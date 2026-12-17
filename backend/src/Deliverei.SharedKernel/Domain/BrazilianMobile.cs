namespace Deliverei.SharedKernel.Domain;

/// Celular brasileiro em E.164 (ADR-0062 item 5): `+55`, DDD que existe, o 9 e mais 8 dígitos que não sejam todos iguais.
/// Não prova que a linha existe nem que é da pessoa: isso é o código por WhatsApp.
public static class BrazilianMobile
{
    public const string Message = "Informe um celular válido com DDD, ex.: (34) 99999-1234.";

    /// DDDs em uso (Plano Geral de Numeração, Anatel).
    private static readonly HashSet<string> AreaCodes =
    [
        "11", "12", "13", "14", "15", "16", "17", "18", "19",
        "21", "22", "24", "27", "28",
        "31", "32", "33", "34", "35", "37", "38",
        "41", "42", "43", "44", "45", "46", "47", "48", "49",
        "51", "53", "54", "55",
        "61", "62", "63", "64", "65", "66", "67", "68", "69",
        "71", "73", "74", "75", "77", "79",
        "81", "82", "83", "84", "85", "86", "87", "88", "89",
        "91", "92", "93", "94", "95", "96", "97", "98", "99",
    ];

    public static bool IsValid(string? e164)
    {
        if (e164 is not { Length: 14 } || !e164.StartsWith("+55", StringComparison.Ordinal) || !e164.Skip(1).All(char.IsAsciiDigit))
        {
            return false;
        }

        var subscriber = e164[6..];
        return AreaCodes.Contains(e164[3..5]) && e164[5] == '9' && subscriber.Any(c => c != subscriber[0]);
    }
}
