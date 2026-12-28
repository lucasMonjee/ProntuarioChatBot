namespace ProntuarioChatBot.Application.Common;

public static class Fmt
{
    public static string ShortId(Guid id) => id.ToString("N")[..8].ToUpperInvariant();

    public static string Cpf(string? digits) =>
        digits is { Length: 11 } ? $"{digits[..3]}.{digits[3..6]}.{digits[6..9]}-{digits[9..]}" : "—";

    /// <summary>CPF mascarado para listagens: ***.***.***-34.</summary>
    public static string CpfMasked(string? digits) => digits is { Length: 11 } ? $"***.***.***-{digits[9..]}" : "—";

    public static string Phone(string? e164)
    {
        if (string.IsNullOrWhiteSpace(e164)) return "—";
        if (e164.StartsWith("+55") && e164.Length is 13 or 14)
        {
            var n = e164[3..];
            return n.Length == 11 ? $"({n[..2]}) {n[2..7]}-{n[7..]}" : $"({n[..2]}) {n[2..6]}-{n[6..]}";
        }
        return e164;
    }

    public static string Age(DateOnly? birth, DateOnly today)
    {
        if (birth is null) return "—";
        var years = today.Year - birth.Value.Year;
        if (birth.Value > today.AddYears(-years)) years--;
        return years >= 0 ? $"{years} anos" : "—";
    }

    public static string Date(DateOnly? d) => d?.ToString("dd/MM/yyyy") ?? "—";
}
