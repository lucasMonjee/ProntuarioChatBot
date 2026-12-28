using System.Net;
using Microsoft.EntityFrameworkCore;

namespace ProntuarioChatBot.Tests;

public class UsersMvcTests : IClassFixture<MvcFactory>
{
    private readonly MvcFactory _f;
    public UsersMvcTests(MvcFactory f) => _f = f;

    [Fact]
    public async Task Non_admin_cannot_open_user_management()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional);
        var response = await client.GetAsync("/Users");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/Account/AccessDenied", response.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Professional_with_forged_administrative_permission_is_still_denied()
    {
        var (client, _) = await _f.LoginAsync(UserRole.Professional, RolePermissions.All);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Users")).StatusCode);
    }

    [Fact]
    public async Task Admin_lists_creates_and_edits_users()
    {
        var (client, _) = await _f.LoginAsync();
        var email = $"nova-{Guid.NewGuid():N}@example.test";

        Assert.Contains("Novo usuário", await client.GetHtmlAsync("/Users"));
        await client.GetHtmlAsync("/Users/Create");

        var create = await client.PostFormAsync("/Users/Create", new Dictionary<string, string>
        {
            ["Name"] = "Maria Recepção", ["Email"] = email, ["Role"] = "Assistant", ["JobTitle"] = "Recepcionista",
            ["Password"] = "Senha1234", ["ConfirmPassword"] = "Senha1234", ["IsActive"] = "true",
            ["PermissionNames"] = "ViewPatients",
        }.Select(kv => kv), "/Users/Create");
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);

        var created = _f.Run((db, _) => db.Users.Single(u => u.Email == email));
        Assert.Equal(UserRole.Assistant, created.Role);
        Assert.True(created.Permissions.HasFlag(Permission.ViewPatients));
        Assert.False(created.Permissions.HasFlag(Permission.ManageUsers));

        var list = await client.GetHtmlAsync("/Users?search=Maria");
        Assert.Contains("Maria Recepção", list);
        Assert.Contains("Recepcionista", await client.GetHtmlAsync($"/Users/Details/{created.Id}"));

        var edit = await client.PostFormAsync($"/Users/Edit/{created.Id}", new Dictionary<string, string>
        {
            ["Name"] = "Maria Souza", ["Email"] = email, ["Role"] = "Assistant", ["IsActive"] = "true",
            ["PermissionNames"] = "ViewPatients",
        }.Select(kv => kv), $"/Users/Edit/{created.Id}");
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Equal("Maria Souza", _f.Run((db, _) => db.Users.Single(u => u.Id == created.Id).Name));
    }

    [Fact]
    public async Task Duplicate_email_and_weak_password_are_rejected_with_messages()
    {
        var (client, _) = await _f.LoginAsync();
        var existing = _f.CreateUser();

        var response = await client.PostFormAsync("/Users/Create", new Dictionary<string, string>
        {
            ["Name"] = "Duplicada", ["Email"] = existing.Email!, ["Role"] = "Assistant",
            ["Password"] = "123", ["ConfirmPassword"] = "123", ["IsActive"] = "true",
        }.Select(kv => kv), "/Users/Create");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("Já existe um usuário com este e-mail.", html);
    }

    [Fact]
    public async Task Administrative_permissions_are_never_granted_to_non_administrators()
    {
        var (client, _) = await _f.LoginAsync();
        var email = $"x-{Guid.NewGuid():N}@example.test";
        await client.PostFormAsync("/Users/Create", new List<KeyValuePair<string, string>>
        {
            new("Name", "Sem Poder"), new("Email", email), new("Role", "Professional"),
            new("Password", "Senha1234"), new("ConfirmPassword", "Senha1234"), new("IsActive", "true"),
            new("PermissionNames", "ViewPatients"), new("PermissionNames", "ManageUsers"), new("PermissionNames", "ManageSettings"),
        }, "/Users/Create");

        var user = _f.Run((db, _) => db.Users.Single(u => u.Email == email));
        Assert.False(user.Permissions.HasFlag(Permission.ManageUsers));
        Assert.False(user.Permissions.HasFlag(Permission.ManageSettings));
    }

    [Fact]
    public async Task Deactivating_a_user_revokes_the_open_session()
    {
        var (admin, _) = await _f.LoginAsync();
        var (victim, victimUser) = await _f.LoginAsync(UserRole.Professional);
        Assert.Equal(HttpStatusCode.OK, (await victim.GetAsync("/Patients")).StatusCode);

        var response = await admin.PostFormAsync($"/Users/SetActive/{victimUser.Id}",
            new { active = "false" }, $"/Users/Details/{victimUser.Id}");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var after = await victim.GetAsync("/Patients");
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Contains("/Account/SessionExpired", after.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Admin_cannot_deactivate_or_demote_themselves()
    {
        var (client, admin) = await _f.LoginAsync();

        await client.PostFormAsync($"/Users/SetActive/{admin.Id}", new { active = "false" }, $"/Users/Details/{admin.Id}");
        Assert.True(_f.Run((db, _) => db.Users.Single(u => u.Id == admin.Id).IsActive));

        var edit = await client.PostFormAsync($"/Users/Edit/{admin.Id}", new Dictionary<string, string>
        {
            ["Name"] = admin.Name, ["Email"] = admin.Email!, ["Role"] = "Assistant", ["IsActive"] = "true",
        }.Select(kv => kv), $"/Users/Edit/{admin.Id}");
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.Equal(UserRole.Administrator, _f.Run((db, _) => db.Users.Single(u => u.Id == admin.Id).Role));
    }

    [Fact]
    public async Task Reset_link_is_emailed_to_the_user()
    {
        var (admin, _) = await _f.LoginAsync();
        var target = _f.CreateUser(UserRole.Assistant);
        var before = _f.Emails.Sent.Count;

        var response = await admin.PostFormAsync($"/Users/SendResetLink/{target.Id}", new { }, $"/Users/Details/{target.Id}");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(_f.Emails.Sent.Skip(before), m => m.To == target.Email);
    }
}
