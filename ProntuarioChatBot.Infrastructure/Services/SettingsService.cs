using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;
using ProntuarioChatBot.Application.Abstractions;
using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Application.Configuration;
using ProntuarioChatBot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using ProntuarioChatBot.Domain;

namespace ProntuarioChatBot.Infrastructure.Services;

public sealed class SettingsService(
    IServiceScopeFactory scopes,
    IConfiguration config,
    IDataProtectionProvider dataProtection,
    IMemoryCache cache,
    TimeProvider time,
    ILogger<SettingsService> log) : IRuntimeSettings, ISettingsAdmin
{
    private const string EncPrefix = "enc:v1:";
    private readonly IDataProtector _protector = dataProtection.CreateProtector("AppSettings.v1");

    public Task<OllamaOptions> GetOllamaAsync(CancellationToken ct = default) => GetAsync<OllamaOptions>("Ollama", ct);
    public Task<EvolutionOptions> GetEvolutionAsync(CancellationToken ct = default) => GetAsync<EvolutionOptions>("Evolution", ct);
    public Task<SmtpOptions> GetSmtpAsync(CancellationToken ct = default) => GetAsync<SmtpOptions>("Smtp", ct);
    public Task<ProfessionalInfo> GetProfessionalAsync(CancellationToken ct = default) => GetAsync<ProfessionalInfo>("Professional", ct);
    public Task<PlatformInfo> GetPlatformAsync(CancellationToken ct = default) => GetAsync<PlatformInfo>("Platform", ct);

    public async Task<T> GetAsync<T>(string section, CancellationToken ct = default) where T : class, new()
    {
        var overrides = await LoadRawAsync(section, ct);
        var value = config.GetSection(section).Get<T>() ?? new T();
        foreach (var prop in Props(typeof(T)))
        {
            if (overrides.TryGetValue(prop.Name, out var raw) && TryParse(prop.PropertyType, raw, out var parsed))
                prop.SetValue(value, parsed);
        }
        return value;
    }

    public async Task<(T Value, HashSet<string> SecretsSet)> LoadMaskedAsync<T>(string section, CancellationToken ct = default)
        where T : class, new()
    {
        var value = await GetAsync<T>(section, ct);
        var set = new HashSet<string>();
        foreach (var prop in Props(typeof(T)).Where(IsSecret))
        {
            if (!string.IsNullOrEmpty(prop.GetValue(value) as string)) set.Add(prop.Name);
            prop.SetValue(value, "");
        }
        return (value, set);
    }

    public async Task SaveAsync<T>(string section, T value, CancellationToken ct = default) where T : class
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = time.GetUtcNow().UtcDateTime;

        foreach (var prop in Props(typeof(T)))
        {
            var text = Format(prop.GetValue(value));
            var secret = IsSecret(prop);
            if (secret && string.IsNullOrEmpty(text)) continue; // em branco = manter

            var key = $"{section}.{prop.Name}";
            var stored = secret ? EncPrefix + _protector.Protect(text) : text;
            var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
            if (row is null) db.AppSettings.Add(new AppSetting { Key = key, Value = stored, IsSecret = secret, UpdatedAt = now });
            else { row.Value = stored; row.IsSecret = secret; row.UpdatedAt = now; }
        }
        await db.SaveChangesAsync(ct);
        cache.Remove(CacheKey(section));
    }

    public async Task ClearSecretAsync(string section, string property, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var key = $"{section}.{property}";
        await db.AppSettings.Where(s => s.Key == key).ExecuteDeleteAsync(ct);
        cache.Remove(CacheKey(section));
    }

    private async Task<Dictionary<string, string>> LoadRawAsync(string section, CancellationToken ct)
    {
        var result = await cache.GetOrCreateAsync(CacheKey(section), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var prefix = section + ".";
            var rows = await db.AppSettings.AsNoTracking().Where(s => s.Key.StartsWith(prefix)).ToListAsync(ct);
            return rows.ToDictionary(r => r.Key[prefix.Length..], r => r.IsSecret ? Decrypt(r.Value) : r.Value);
        });
        return result ?? new Dictionary<string, string>();
    }

    private string Decrypt(string stored)
    {
        if (!stored.StartsWith(EncPrefix)) return "";
        try { return _protector.Unprotect(stored[EncPrefix.Length..]); }
        catch (Exception ex)
        {
            log.LogError(ex, "Não foi possível descriptografar uma configuração secreta (chaves de proteção alteradas?).");
            return "";
        }
    }

    private static string CacheKey(string section) => "settings:" + section;
    private static bool IsSecret(PropertyInfo p) => p.GetCustomAttribute<SecretAttribute>() is not null;

    private static IEnumerable<PropertyInfo> Props(Type t) => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite &&
                    (p.PropertyType == typeof(string) || p.PropertyType == typeof(int) ||
                     p.PropertyType == typeof(double) || p.PropertyType == typeof(bool)));

    private static string Format(object? value) => value switch
    {
        null => "",
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        bool b => b ? "true" : "false",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private static bool TryParse(Type type, string raw, out object? value)
    {
        value = null;
        if (type == typeof(string)) { value = raw; return true; }
        if (type == typeof(int) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) { value = i; return true; }
        if (type == typeof(double) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) { value = d; return true; }
        if (type == typeof(bool) && bool.TryParse(raw, out var b)) { value = b; return true; }
        return false;
    }
}
