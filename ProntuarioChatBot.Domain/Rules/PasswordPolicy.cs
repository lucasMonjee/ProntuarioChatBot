namespace ProntuarioChatBot.Domain;

public static class PasswordPolicy
{
    public const int MinLength = 8;

    public static IEnumerable<string> Validate(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            yield return $"A senha deve ter pelo menos {MinLength} caracteres.";
        if (password is null) yield break;
        if (!password.Any(char.IsLetter)) yield return "A senha deve conter ao menos uma letra.";
        if (!password.Any(char.IsDigit)) yield return "A senha deve conter ao menos um número.";
    }
}
