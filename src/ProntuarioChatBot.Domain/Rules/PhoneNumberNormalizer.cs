namespace ProntuarioChatBot.Domain;

/// <summary>Padroniza números de telefone para E.164 (ex.: +5511999998888).</summary>
public static class PhoneNumberNormalizer
{
    public const string DefaultCountryCode = "55";

    /// <summary>
    /// Converte um JID do WhatsApp (ex.: 5511999998888:12@s.whatsapp.net) para E.164.
    /// Retorna null para grupos, listas de transmissão, @lid e qualquer coisa que não seja um número.
    /// </summary>
    public static string? FromJid(string? jid)
    {
        if (string.IsNullOrWhiteSpace(jid)) return null;
        var at = jid.IndexOf('@');
        if (at <= 0) return null;

        var domain = jid[(at + 1)..];
        if (domain is not ("s.whatsapp.net" or "c.us")) return null;

        var user = jid[..at];
        var colon = user.IndexOf(':'); // sufixo de dispositivo
        if (colon >= 0) user = user[..colon];

        return user.All(char.IsAsciiDigit) ? ToE164(user) : null;
    }

    /// <summary>
    /// Normaliza um número digitado por uma pessoa. Números internacionais devem começar com "+"
    /// (ou "00"); números com 10/11 dígitos sem prefixo são tratados como nacionais (Brasil).
    /// </summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim();

        if (text.Any(c => !(char.IsAsciiDigit(c) || c is ' ' or '-' or '(' or ')' or '.' or '+'))) return null;
        if (text.LastIndexOf('+') > 0) return null; // "+" só é válido na primeira posição

        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());

        if (text.StartsWith('+')) return ToE164(digits);
        if (digits.StartsWith("00")) return ToE164(digits[2..]);
        if (digits.Length is 10 or 11) return ToE164(DefaultCountryCode + digits);
        return ToE164(digits);
    }

    /// <summary>
    /// Formas equivalentes de um mesmo número para consulta. No Brasil o WhatsApp pode entregar
    /// celulares sem o nono dígito; ambas as formas identificam a mesma linha.
    /// </summary>
    public static IReadOnlyList<string> LookupVariants(string e164)
    {
        var variants = new List<string> { e164 };
        if (e164.StartsWith("+55"))
        {
            var national = e164[3..];
            if (national.Length == 11 && national[2] == '9')
                variants.Add("+55" + national[..2] + national[3..]);
            else if (national.Length == 10 && national[2] is >= '6' and <= '9')
                variants.Add("+55" + national[..2] + "9" + national[2..]);
        }
        return variants;
    }

    /// <summary>Máscara para logs (LGPD): +55*******8888.</summary>
    public static string Mask(string? phone)
    {
        if (string.IsNullOrEmpty(phone) || phone.Length <= 7) return "***";
        return phone[..3] + new string('*', phone.Length - 7) + phone[^4..];
    }

    private static string? ToE164(string digits) =>
        digits.Length is >= 8 and <= 15 && digits[0] != '0' ? "+" + digits : null;
}
