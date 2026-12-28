namespace ProntuarioChatBot.Domain;

public static class EmailAddress
{
    /// <summary>Normaliza (minúsculas, sem espaços). Null se inválido.</summary>
    public static string? Normalize(string? email)
    {
        var value = email?.Trim().ToLowerInvariant();
        return !string.IsNullOrEmpty(value) && value.Length <= 320 && System.Net.Mail.MailAddress.TryCreate(value, out var m)
               && m.Address == value ? value : null;
    }
}
