namespace ProntuarioChatBot.Domain;

public static class CpfValidator
{
    /// <summary>Somente os dígitos do valor informado (vazio se não houver).</summary>
    public static string Digits(string? value) => new((value ?? "").Where(char.IsAsciiDigit).ToArray());

    public static bool IsValid(string digits)
    {
        if (digits.Length != 11 || digits.Distinct().Count() == 1) return false;
        for (var len = 9; len < 11; len++)
        {
            var sum = 0;
            for (var i = 0; i < len; i++) sum += (digits[i] - '0') * (len + 1 - i);
            var check = sum * 10 % 11 % 10;
            if (digits[len] - '0' != check) return false;
        }
        return true;
    }
}
