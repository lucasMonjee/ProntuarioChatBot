using System.Net;
using System.Net.Http.Json;
using System.Text;
using ProntuarioChatBot.Api.Admin;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ProntuarioChatBot.Tests;

public class WebhookHttpTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public WebhookHttpTests(ApiFactory factory) => _factory = factory;

    private static string Body(string jid, string id, bool fromMe = false) => $$$$"""
        {"event":"messages.upsert","instance":"clinica","sender":"5511000000000@s.whatsapp.net",
         "data":{"key":{"remoteJid":"{{{{jid}}}}","fromMe":{{{{(fromMe ? "true" : "false")}}}},"id":"{{{{id}}}}"},
                 "pushName":"X","message":{"conversation":"Olá"}}}
        """;

    private Task<HttpResponseMessage> Post(string body, string? secret)
    {
        var client = _factory.CreateClient();
        var req = new HttpRequestMessage(HttpMethod.Post, "/webhooks/evolution")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (secret is not null) req.Headers.Add("apikey", secret);
        return client.SendAsync(req);
    }

    [Fact]
    public async Task Missing_or_wrong_secret_is_rejected_and_nothing_runs()
    {
        _factory.Authorize();
        var before = _factory.Agent.Requests.Count;

        var noHeader = await Post(Body(Harness.Jid(Harness.ProfessionalPhone), "H1"), null);
        var wrong = await Post(Body(Harness.Jid(Harness.ProfessionalPhone), "H2"), "nope");

        Assert.Equal(HttpStatusCode.Unauthorized, noHeader.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(before, _factory.Agent.Requests.Count);
    }

    [Fact]
    public async Task Unauthorized_sender_gets_an_empty_200_and_never_reaches_the_agent()
    {
        _factory.InScope(_ => { });
        var before = _factory.Agent.Requests.Count;

        var res = await Post(Body("5521977776666@s.whatsapp.net", "H3"), ApiFactory.WebhookSecret);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("", await res.Content.ReadAsStringAsync());
        Assert.Equal(before, _factory.Agent.Requests.Count);
    }

    [Fact]
    public async Task Authorized_sender_reaches_the_agent_and_a_retry_does_not_repeat_it()
    {
        _factory.Authorize("+5531955554444");
        var before = _factory.Agent.Requests.Count;
        var body = Body("5531955554444@s.whatsapp.net", "H4");

        Assert.Equal(HttpStatusCode.OK, (await Post(body, ApiFactory.WebhookSecret)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Post(body, ApiFactory.WebhookSecret)).StatusCode);

        Assert.Equal(before + 1, _factory.Agent.Requests.Count);
    }

    [Fact]
    public async Task Garbage_body_with_valid_secret_is_ignored()
    {
        var res = await Post("{not json", ApiFactory.WebhookSecret);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }
}

public class AdminHttpTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;
    public AdminHttpTests(ApiFactory factory) => _factory = factory;

    private HttpClient Admin(string? key = ApiFactory.AdminKey)
    {
        var c = _factory.CreateClient();
        if (key is not null) c.DefaultRequestHeaders.Add("X-Admin-Key", key);
        return c;
    }

    private Guid NewUser()
    {
        var id = Guid.Empty;
        _factory.InScope(db =>
        {
            var u = new AppUser { Name = "Usuária", CanUseAgent = true, CreatedAt = DateTime.UtcNow };
            db.Users.Add(u);
            db.SaveChanges();
            id = u.Id;
        });
        return id;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task Admin_endpoints_require_the_admin_key(string? key)
    {
        var res = await Admin(key).GetAsync("/api/admin/authorized-phones");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Full_lifecycle_create_list_deactivate_update_delete()
    {
        var userId = NewUser();
        var c = Admin();

        var created = await c.PostAsJsonAsync("/api/admin/authorized-phones",
            new CreateAuthorizedPhoneRequest("(41) 99999-0001", userId));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var dto = (await created.Content.ReadFromJsonAsync<PhoneListItem>())!;
        Assert.Equal("+5541999990001", dto.PhoneNumber); // armazenado em E.164
        Assert.True(dto.IsActive);

        var list = await c.GetFromJsonAsync<List<PhoneListItem>>("/api/admin/authorized-phones");
        Assert.Contains(list!, x => x.Id == dto.Id && x.UserName == "Usuária");

        var off = await c.PatchAsJsonAsync($"/api/admin/authorized-phones/{dto.Id}/active", new SetActiveRequest(false));
        Assert.False((await off.Content.ReadFromJsonAsync<PhoneListItem>())!.IsActive);

        var upd = await c.PutAsJsonAsync($"/api/admin/authorized-phones/{dto.Id}",
            new UpdateAuthorizedPhoneRequest("+5541999990002", userId));
        Assert.Equal("+5541999990002", (await upd.Content.ReadFromJsonAsync<PhoneListItem>())!.PhoneNumber);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/admin/authorized-phones/{dto.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/admin/authorized-phones/{dto.Id}")).StatusCode);
    }

    [Fact]
    public async Task Invalid_phone_unknown_user_and_duplicates_are_rejected()
    {
        var userId = NewUser();
        var c = Admin();

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/admin/authorized-phones",
            new CreateAuthorizedPhoneRequest("telefone", userId))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/admin/authorized-phones",
            new CreateAuthorizedPhoneRequest("+5541999990010", Guid.NewGuid()))).StatusCode);

        Assert.Equal(HttpStatusCode.Created, (await c.PostAsJsonAsync("/api/admin/authorized-phones",
            new CreateAuthorizedPhoneRequest("+5541999990011", userId))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/admin/authorized-phones",
            new CreateAuthorizedPhoneRequest("(41) 99999-0011", userId))).StatusCode);
        // mesma linha sem o nono dígito também conta como duplicada
        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsJsonAsync("/api/admin/authorized-phones",
            new CreateAuthorizedPhoneRequest("+554199990011", userId))).StatusCode);
    }

    [Fact]
    public async Task Deactivating_a_number_ends_its_session_and_blocks_further_messages()
    {
        var userId = NewUser();
        var c = Admin();
        var dto = (await (await c.PostAsJsonAsync("/api/admin/authorized-phones",
            new CreateAuthorizedPhoneRequest("+5541999990020", userId))).Content.ReadFromJsonAsync<PhoneListItem>())!;

        string Body(string id) => $$$$"""
            {"event":"messages.upsert","data":{"key":{"remoteJid":"5541999990020@s.whatsapp.net","fromMe":false,"id":"{{{{id}}}}"},
             "message":{"conversation":"oi"}}}
            """;
        async Task<HttpStatusCode> Send(string id)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/webhooks/evolution")
                { Content = new StringContent(Body(id), Encoding.UTF8, "application/json") };
            req.Headers.Add("apikey", ApiFactory.WebhookSecret);
            return (await _factory.CreateClient().SendAsync(req)).StatusCode;
        }

        var before = _factory.Agent.Requests.Count;
        await Send("D1");
        Assert.Equal(before + 1, _factory.Agent.Requests.Count);
        _factory.InScope(db => Assert.Equal(1, db.ConversationSessions.Count(s => s.IsActive)));

        await c.PatchAsJsonAsync($"/api/admin/authorized-phones/{dto.Id}/active", new SetActiveRequest(false));
        _factory.InScope(db => Assert.Equal(0, db.ConversationSessions.Count(s => s.IsActive)));

        await Send("D2");
        Assert.Equal(before + 1, _factory.Agent.Requests.Count); // segunda mensagem não chegou ao agente
    }
}
