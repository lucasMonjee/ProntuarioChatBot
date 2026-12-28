namespace ProntuarioChatBot.Application.Common;

/// <summary>Conversão de horários UTC (banco) para o fuso da clínica (exibição).</summary>
public static class AppTime
{
    private static TimeZoneInfo _zone = Resolve("America/Sao_Paulo");

    public static void Configure(string? zoneId) => _zone = Resolve(zoneId);

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone);

    public static string Format(DateTime? utc, string format = "dd/MM/yyyy HH:mm") =>
        utc is null ? "—" : ToLocal(utc.Value).ToString(format);

    private static TimeZoneInfo Resolve(string? id)
    {
        foreach (var candidate in new[] { id, "E. South America Standard Time", "America/Sao_Paulo" })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try { return TimeZoneInfo.FindSystemTimeZoneById(candidate); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Utc;
    }
}
