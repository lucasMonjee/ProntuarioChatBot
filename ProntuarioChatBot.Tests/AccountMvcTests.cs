using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace ProntuarioChatBot.Tests;

public class AccountMvcTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public AccountMvcTests(MvcFactory f) => _f = f;

    [Fact]
    public async Task Anonymous_visitor_is_sent_to_login_with_return_url()
    {
        _f.Run((db, _) => 0);
        var response = await _f.NewClient().GetAsync("/Patients");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Account/Login", response.Headers.Location!.OriginalString);
        Assert.Contains("returnUrl=%2FPatients", response.Headers.Location.OriginalString);
    }

    [Fact]
    public async Task Login_page_renders_with_form_and_security_headers()
    {
        var client = _f.NewClient();
        var response = await client.GetAsync("/Account/Login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("frame-ancestors 'none'", string.Join(";", response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("Entrar", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Valid_credentials_open_the_dashboard_and_logout_closes_it()
    {
        var user = _f.CreateUser();
        var client = _f.NewClient();

        var login = await client.LoginAsync(user.Email!, MvcFactory.Password);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/", login.Headers.Location!.OriginalString);

        var home = await client.GetHtmlAsync("/");
        Assert.Contains("Painel", home);

        var logout = await client.PostFormAsync("/Account/Logout", new { }, "/");
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Wrong_password_shows_a_generic_error_and_unknown_email_is_indistinguishable()
    {
        var user = _f.CreateUser();
        var client = _f.NewClient();

        var wrong = await (await client.LoginAsync(user.Email!, "errada123")).Content.ReadAsStringAsync();
        var unknown = await (await client.LoginAsync("ninguem@example.test", "errada123")).Content.ReadAsStringAsync();

        Assert.Contains("E-mail ou senha inválidos.", wrong);
        Assert.Contains("E-mail ou senha inválidos.", unknown);
    }

    [Fact]
    public async Task Five_failures_lock_the_account_even_for_the_right_password()
    {
        var user = _f.CreateUser();
        var client = _f.NewClient();
        for (var i = 0; i < 5; i++) await client.LoginAsync(user.Email!, "errada123");

        var response = await client.LoginAsync(user.Email!, MvcFactory.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Muitas tentativas", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Deactivated_account_cannot_sign_in()
    {
        var user = _f.CreateUser(active: false);

        var response = await _f.NewClient().LoginAsync(user.Email!, MvcFactory.Password);

        Assert.Contains("desativada", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Open_session_stops_working_when_the_user_is_deactivated_and_shows_session_expired()
    {
        var (client, user) = await _f.LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);

        _f.Run((db, _) => db.Users.Where(u => u.Id == user.Id).ExecuteUpdate(u => u.SetProperty(x => x.IsActive, false)));

        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/Account/SessionExpired", response.Headers.Location!.OriginalString);
        Assert.Contains("sessão expirou", await client.GetHtmlAsync(response.Headers.Location.OriginalString));
    }

    [Fact]
    public async Task Open_redirect_through_return_url_is_blocked()
    {
        var user = _f.CreateUser();
        var client = _f.NewClient();
        var response = await client.PostFormAsync("/Account/Login",
            new { Email = user.Email, Password = MvcFactory.Password, ReturnUrl = "https://evil.example/phish" }, "/Account/Login");

        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Post_without_antiforgery_token_is_rejected()
    {
        var user = _f.CreateUser();
        var response = await _f.NewClient().PostAsync("/Account/Login", new FormUrlEncodedContent(
            [new("Email", user.Email!), new("Password", MvcFactory.Password)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Password_reset_flow_end_to_end_invalidates_the_old_password_and_the_link()
    {
        var user = _f.CreateUser(email: "reset@example.test");
        var client = _f.NewClient();

        var forgot = await client.PostFormAsync("/Account/ForgotPassword", new { Email = "reset@example.test" }, "/Account/ForgotPassword");
        Assert.Contains("Se o e-mail estiver cadastrado", await forgot.Content.ReadAsStringAsync());
        var mail = Assert.Single(_f.Emails.Sent, e => e.To == "reset@example.test");
        var link = Regex.Match(mail.Body, "href=\"([^\"]+)\"").Groups[1].Value;
        var path = new Uri(link).PathAndQuery;

        Assert.Contains("Criar nova senha", await client.GetHtmlAsync(path));
        var token = Uri.UnescapeDataString(path.Split("token=")[1]);

        var weak = await client.PostFormAsync("/Account/ResetPassword", new { Token = token, Password = "curta", ConfirmPassword = "curta" }, path);
        Assert.Contains("pelo menos 8 caracteres", await weak.Content.ReadAsStringAsync());

        var done = await client.PostFormAsync("/Account/ResetPassword",
            new { Token = token, Password = "NovaSenha99", ConfirmPassword = "NovaSenha99" }, path);
        Assert.Equal(HttpStatusCode.Redirect, done.StatusCode);

        Assert.Contains("E-mail ou senha inválidos.", await (await client.LoginAsync("reset@example.test", MvcFactory.Password)).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await client.LoginAsync("reset@example.test", "NovaSenha99")).StatusCode);
        Assert.Contains("inválido ou expirado", await client.GetHtmlAsync(path.Replace("/Account/ResetPassword", "/Account/ResetPassword")));
    }

    [Fact]
    public async Task Forgot_password_for_unknown_email_sends_nothing_but_answers_the_same()
    {
        var before = _f.Emails.Sent.Count;
        var response = await _f.NewClient().PostFormAsync("/Account/ForgotPassword", new { Email = "naoexiste@example.test" }, "/Account/ForgotPassword");

        Assert.Contains("Se o e-mail estiver cadastrado", await response.Content.ReadAsStringAsync());
        Assert.Equal(before, _f.Emails.Sent.Count);
    }

    [Fact]
    public async Task Access_denied_page_renders_for_a_user_without_permission()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Assistant);

        var response = await client.GetAsync("/Settings");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
        Assert.Contains("Acesso negado", await client.GetHtmlAsync(response.Headers.Location.OriginalString, HttpStatusCode.Forbidden));
    }

    [Fact]
    public async Task Unknown_page_shows_the_friendly_404()
    {
        var (client, _) = await _f.LoginAsync();
        Assert.Contains("Página não encontrada", await client.GetHtmlAsync("/nao-existe", HttpStatusCode.NotFound));
    }
}
