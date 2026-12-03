using System.Reflection;

namespace ProntuarioChatBot.Tests;

/// <summary>
/// Protege a regra de dependência da Clean Architecture:
/// Domain ← Application ← Infrastructure ← (Web | Api). Quebrar a direção faz o teste falhar.
/// </summary>
public class ArchitectureTests
{
    private static readonly Assembly Domain = typeof(AppUser).Assembly;
    private static readonly Assembly Application = typeof(ProntuarioChatBot.Application.DependencyInjection).Assembly;
    private static readonly Assembly Infrastructure = typeof(AppDbContext).Assembly;
    private static readonly Assembly Web = typeof(ProntuarioChatBot.Web.WebMarker).Assembly;
    private static readonly Assembly Api = typeof(ProntuarioChatBot.Api.ApiMarker).Assembly;

    private static IEnumerable<string> References(Assembly a) =>
        a.GetReferencedAssemblies().Select(r => r.Name!).OrderBy(n => n);

    private static bool Uses(Assembly a, string prefix) => References(a).Any(r => r.StartsWith(prefix, StringComparison.Ordinal));

    [Fact]
    public void Domain_depends_on_no_other_layer_nor_framework_package()
    {
        var refs = References(Domain).ToList();
        Assert.DoesNotContain(refs, r => r.StartsWith("ProntuarioChatBot.", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.EntityFrameworkCore") || r.StartsWith("Microsoft.AspNetCore")
            || r.StartsWith("Npgsql"));
    }

    [Fact]
    public void Application_depends_only_on_Domain_and_has_no_EF_or_AspNet()
    {
        var own = References(Application).Where(r => r.StartsWith("ProntuarioChatBot.", StringComparison.Ordinal)).ToList();
        Assert.Equal(["ProntuarioChatBot.Domain"], own);
        Assert.False(Uses(Application, "Microsoft.EntityFrameworkCore"), "Application não pode conhecer o EF Core.");
        Assert.False(Uses(Application, "Microsoft.AspNetCore"), "Application não pode conhecer o ASP.NET Core.");
        Assert.False(Uses(Application, "Npgsql"));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_hosts()
    {
        var own = References(Infrastructure).Where(r => r.StartsWith("ProntuarioChatBot.", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain("ProntuarioChatBot.Web", own);
        Assert.DoesNotContain("ProntuarioChatBot.Api", own);
        Assert.Contains("ProntuarioChatBot.Application", own);
    }

    [Theory]
    [InlineData("Web")]
    [InlineData("Api")]
    public void Hosts_do_not_touch_the_database_directly_nor_each_other(string host)
    {
        var assembly = host == "Web" ? Web : Api;
        var refs = References(assembly).ToList();
        Assert.DoesNotContain(refs, r => r.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
            && r != "Microsoft.EntityFrameworkCore.Abstractions");
        Assert.DoesNotContain(refs, r => r == (host == "Web" ? "ProntuarioChatBot.Api" : "ProntuarioChatBot.Web"));

        // Nenhum tipo do host pode usar o DbContext (controllers, endpoints, serviços).
        var offenders = assembly.GetTypes()
            .Where(t => t.GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(AppDbContext)))
                        || t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Any(f => f.FieldType == typeof(AppDbContext)))
            .Select(t => t.FullName).ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Domain_entities_keep_behavior_not_only_data()
    {
        // Regras de negócio vivem no domínio: bloqueio por tentativas, expiração de sessão etc.
        var user = new AppUser { Name = "x" };
        var now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 5; i++) user.RegisterFailedLogin(now);
        Assert.True(user.IsLockedOut(now));
        Assert.False(user.IsLockedOut(now.AddMinutes(16)));
    }
}
