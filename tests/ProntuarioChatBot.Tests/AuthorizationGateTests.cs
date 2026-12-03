using Microsoft.EntityFrameworkCore;

namespace ProntuarioChatBot.Tests;

/// <summary>14.2 / 14.6: sem autorização no backend, a IA nunca é acionada e nada é gravado.</summary>
public class AuthorizationGateTests
{
    private static string Jid => Harness.Jid(Harness.ProfessionalPhone);

    [Fact]
    public async Task Authorized_number_reaches_agent_exactly_once_with_its_own_user()
    {
        using var h = new Harness();
        var phone = h.Authorize();

        var outcome = await h.Handler.HandleAsync(Harness.Msg(Jid, text: "Boa tarde"), default);

        Assert.Equal(GateOutcome.Accepted, outcome);
        var req = Assert.Single(h.Agent.Requests);
        Assert.Equal(phone.UserId, req.UserId);
        Assert.Equal("Boa tarde", req.Text);
        Assert.Equal(1, await h.Db.ConversationMessages.CountAsync());
    }

    [Fact]
    public async Task Unknown_number_is_ignored_without_agent_session_or_any_database_write()
    {
        using var h = new Harness();
        h.Authorize(); // existe um número autorizado, mas não é o remetente

        var outcome = await h.Handler.HandleAsync(Harness.Msg(Harness.Jid("+5511988887777")), default);

        Assert.Equal(GateOutcome.NotAuthorized, outcome);
        Assert.Empty(h.Agent.Requests);
        Assert.Equal(0, await h.Db.ConversationSessions.CountAsync());
        Assert.Equal(0, await h.Db.ConversationMessages.CountAsync());
        Assert.Equal(0, await h.Db.ProcessedWebhookMessages.CountAsync());
    }

    [Fact]
    public async Task Deactivated_number_is_ignored()
    {
        using var h = new Harness();
        h.Authorize(active: false);

        var outcome = await h.Handler.HandleAsync(Harness.Msg(Jid), default);

        Assert.Equal(GateOutcome.NotAuthorized, outcome);
        Assert.Empty(h.Agent.Requests);
    }

    [Theory]
    [InlineData(false, true)]  // usuário inativo
    [InlineData(true, false)]  // usuário sem permissão de usar o agente
    public async Task User_without_agent_permission_is_ignored(bool userActive, bool canUseAgent)
    {
        using var h = new Harness();
        h.Authorize(user: h.AddUser(active: userActive, canUseAgent: canUseAgent));

        var outcome = await h.Handler.HandleAsync(Harness.Msg(Jid), default);

        Assert.Equal(GateOutcome.UserNotAllowed, outcome);
        Assert.Empty(h.Agent.Requests);
        Assert.Equal(0, await h.Db.ProcessedWebhookMessages.CountAsync());
    }

    [Fact]
    public async Task Group_messages_are_ignored_even_from_an_authorized_participant()
    {
        using var h = new Harness();
        h.Authorize();

        var outcome = await h.Handler.HandleAsync(
            Harness.Msg("120363000000000000@g.us", participant: Jid), default);

        Assert.Equal(GateOutcome.IgnoredNotIndividual, outcome);
        Assert.Empty(h.Agent.Requests);
    }

    [Fact]
    public async Task Broadcast_and_status_are_ignored()
    {
        using var h = new Harness();
        h.Authorize();

        Assert.Equal(GateOutcome.IgnoredNotIndividual,
            await h.Handler.HandleAsync(Harness.Msg("status@broadcast"), default));
        Assert.Empty(h.Agent.Requests);
    }

    [Fact]
    public async Task Messages_from_the_connected_number_itself_are_ignored_to_prevent_loops()
    {
        using var h = new Harness();
        h.Authorize();

        var outcome = await h.Handler.HandleAsync(Harness.Msg(Jid, fromMe: true), default);

        Assert.Equal(GateOutcome.IgnoredFromSelf, outcome);
        Assert.Empty(h.Agent.Requests);
    }

    [Fact]
    public async Task Message_whose_origin_is_the_connected_number_is_ignored_even_without_fromMe()
    {
        using var h = new Harness();
        h.Authorize(); // o número conectado está (por engano) cadastrado: ainda assim não pode conversar consigo mesmo

        var outcome = await h.Handler.HandleAsync(Harness.Msg(Jid, sender: Jid), default);

        Assert.Equal(GateOutcome.IgnoredFromSelf, outcome);
        Assert.Empty(h.Agent.Requests);
    }

    [Fact]
    public async Task Redelivered_webhook_is_processed_only_once()
    {
        using var h = new Harness();
        h.Authorize();

        var first = await h.Handler.HandleAsync(Harness.Msg(Jid, id: "ABC"), default);
        var second = await h.Handler.HandleAsync(Harness.Msg(Jid, id: "ABC"), default);

        Assert.Equal(GateOutcome.Accepted, first);
        Assert.Equal(GateOutcome.Duplicate, second);
        Assert.Single(h.Agent.Requests);
    }

    [Fact]
    public async Task Rate_limit_stops_message_bursts()
    {
        using var h = new Harness();
        h.Webhook.MaxMessagesPerMinute = 3;
        h.Authorize();

        for (var i = 0; i < 3; i++)
            Assert.Equal(GateOutcome.Accepted, await h.Handler.HandleAsync(Harness.Msg(Jid, id: $"M{i}"), default));

        Assert.Equal(GateOutcome.RateLimited, await h.Handler.HandleAsync(Harness.Msg(Jid, id: "M3"), default));
        Assert.Equal(3, h.Agent.Requests.Count);

        h.Time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(GateOutcome.Accepted, await h.Handler.HandleAsync(Harness.Msg(Jid, id: "M4"), default));
    }

    [Fact]
    public async Task Other_events_and_other_instances_are_ignored()
    {
        using var h = new Harness();
        h.Webhook.InstanceName = "clinica";
        h.Authorize();

        Assert.Equal(GateOutcome.IgnoredEvent,
            await h.Handler.HandleAsync(Harness.Msg(Jid, evt: "connection.update"), default));
        Assert.Equal(GateOutcome.IgnoredEvent,
            await h.Handler.HandleAsync(Harness.Msg(Jid, id: "X", instance: "outra"), default));
        Assert.Empty(h.Agent.Requests);
    }

    [Fact]
    public async Task Event_name_in_upper_snake_case_is_accepted()
    {
        using var h = new Harness();
        h.Authorize();

        Assert.Equal(GateOutcome.Accepted,
            await h.Handler.HandleAsync(Harness.Msg(Jid, evt: "MESSAGES_UPSERT"), default));
    }

    [Fact]
    public async Task Lid_sender_is_resolved_through_the_real_number_field()
    {
        using var h = new Harness();
        h.Authorize();

        var outcome = await h.Handler.HandleAsync(
            Harness.Msg("123456789012345@lid", remoteJidAlt: Jid), default);
        Assert.Equal(GateOutcome.Accepted, outcome);

        var unresolved = await h.Handler.HandleAsync(Harness.Msg("999999999999999@lid", id: "L2"), default);
        Assert.Equal(GateOutcome.IgnoredUnidentifiedSender, unresolved);
        Assert.Single(h.Agent.Requests);
    }

    [Fact]
    public async Task Brazilian_number_delivered_without_the_ninth_digit_matches_the_registered_one()
    {
        using var h = new Harness();
        h.Authorize("+5511999998888");

        var outcome = await h.Handler.HandleAsync(Harness.Msg("551199998888@s.whatsapp.net"), default);

        Assert.Equal(GateOutcome.Accepted, outcome);
    }

    [Fact]
    public async Task Device_suffix_in_jid_does_not_break_matching()
    {
        using var h = new Harness();
        h.Authorize();

        Assert.Equal(GateOutcome.Accepted,
            await h.Handler.HandleAsync(Harness.Msg("5511999998888:12@s.whatsapp.net"), default));
    }

    [Fact]
    public async Task Authorized_message_without_text_is_ignored()
    {
        using var h = new Harness();
        h.Authorize();
        var payload = Harness.Msg(Jid, text: "   ");

        Assert.Equal(GateOutcome.IgnoredNoText, await h.Handler.HandleAsync(payload, default));
        Assert.Empty(h.Agent.Requests);
    }

    [Fact]
    public async Task Malformed_payload_is_ignored()
    {
        using var h = new Harness();
        h.Authorize();

        Assert.Equal(GateOutcome.IgnoredInvalidPayload,
            await h.Handler.HandleAsync(new EvolutionWebhookPayload { Event = "messages.upsert" }, default));
        Assert.Empty(h.Agent.Requests);
    }
}
