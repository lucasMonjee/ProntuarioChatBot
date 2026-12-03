using Microsoft.EntityFrameworkCore;

namespace ProntuarioChatBot.Tests;

public class SessionTests
{
    [Fact]
    public async Task Each_number_gets_its_own_isolated_session_and_history()
    {
        using var h = new Harness();
        var a = h.Authorize("+5511999998888");
        var b = h.Authorize("+5521988887777");

        var sa = await h.Sessions.GetOrCreateAsync(a.Id, a.UserId, default);
        var sb = await h.Sessions.GetOrCreateAsync(b.Id, b.UserId, default);
        await h.Sessions.AppendMessageAsync(sa.Id, a.UserId, MessageRole.User, "segredo de A", default);

        Assert.NotEqual(sa.Id, sb.Id);
        Assert.Empty(await h.Sessions.GetHistoryAsync(sb.Id, b.UserId, 50, default));
        Assert.Single(await h.Sessions.GetHistoryAsync(sa.Id, a.UserId, 50, default));
    }

    [Fact]
    public async Task Cross_user_access_to_a_session_is_refused()
    {
        using var h = new Harness();
        var a = h.Authorize("+5511999998888");
        var b = h.Authorize("+5521988887777");
        var sa = await h.Sessions.GetOrCreateAsync(a.Id, a.UserId, default);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            h.Sessions.GetHistoryAsync(sa.Id, b.UserId, 50, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            h.Sessions.AppendMessageAsync(sa.Id, b.UserId, MessageRole.User, "intruso", default));
    }

    [Fact]
    public async Task Active_session_is_reused_until_it_idles_out_then_a_new_one_starts()
    {
        using var h = new Harness();
        var p = h.Authorize();

        var s1 = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);
        h.Time.Advance(TimeSpan.FromMinutes(h.SessionOpts.IdleTimeoutMinutes - 1));
        var s2 = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);
        Assert.Equal(s1.Id, s2.Id);

        h.Time.Advance(TimeSpan.FromMinutes(h.SessionOpts.IdleTimeoutMinutes + 1));
        var s3 = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);

        Assert.NotEqual(s1.Id, s3.Id);
        var old = await h.Db.ConversationSessions.AsNoTracking().SingleAsync(s => s.Id == s1.Id);
        Assert.False(old.IsActive);
        Assert.Equal("idle-timeout", old.EndReason);
        // O histórico da sessão expirada não vaza para a nova.
        Assert.Empty(await h.Sessions.GetHistoryAsync(s3.Id, p.UserId, 50, default));
    }

    [Fact]
    public async Task Reassigning_the_number_to_another_user_never_reuses_the_old_session()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var other = h.AddUser("Outro");
        var s1 = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);

        var s2 = await h.Sessions.GetOrCreateAsync(p.Id, other.Id, default);

        Assert.NotEqual(s1.Id, s2.Id);
        Assert.Equal(other.Id, s2.UserId);
    }

    [Fact]
    public async Task Ending_active_sessions_revokes_access_immediately()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var s = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);

        await h.Sessions.EndActiveSessionsAsync(p.Id, "deactivated", default);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            h.Sessions.AppendMessageAsync(s.Id, p.UserId, MessageRole.User, "x", default));
    }

    [Fact]
    public async Task Maintenance_expires_idle_sessions_and_purges_old_history()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var s = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);
        await h.Sessions.AppendMessageAsync(s.Id, p.UserId, MessageRole.User, "oi", default);
        var maintenance = new SessionMaintenance(h.Conversations,
            Microsoft.Extensions.Options.Options.Create(h.SessionOpts), h.Time);

        h.Time.Advance(TimeSpan.FromMinutes(h.SessionOpts.IdleTimeoutMinutes + 1));
        await maintenance.RunOnceAsync(default);
        Assert.False((await h.Db.ConversationSessions.AsNoTracking().SingleAsync()).IsActive);
        Assert.Equal(1, await h.Db.ConversationMessages.CountAsync());

        h.Time.Advance(TimeSpan.FromDays(h.SessionOpts.RetentionDays + 1));
        await maintenance.RunOnceAsync(default);
        Assert.Equal(0, await h.Db.ConversationSessions.CountAsync());
        Assert.Equal(0, await h.Db.ConversationMessages.CountAsync());
    }

    [Fact]
    public async Task Database_allows_only_one_active_session_per_number()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var now = h.Time.GetUtcNow().UtcDateTime;
        h.Db.ConversationSessions.Add(new ConversationSession
            { AuthorizedPhoneNumberId = p.Id, UserId = p.UserId, CreatedAt = now, LastActivityAt = now });
        h.Db.ConversationSessions.Add(new ConversationSession
            { AuthorizedPhoneNumberId = p.Id, UserId = p.UserId, CreatedAt = now, LastActivityAt = now });

        await Assert.ThrowsAsync<DbUpdateException>(() => h.Db.SaveChangesAsync());
    }
}

public class PatientAccessTests
{
    [Fact]
    public async Task Access_is_denied_by_default_even_for_an_authorized_user()
    {
        using var h = new Harness();
        var p = h.Authorize();

        Assert.False(await h.Guard.CanAccessAsync(p.UserId, Guid.NewGuid(), PatientAccessLevel.Read, default));
    }

    [Fact]
    public async Task Access_follows_explicit_grants_per_patient_and_level()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var granted = Guid.NewGuid();
        var other = Guid.NewGuid();
        h.Db.UserPatientAccesses.Add(new UserPatientAccess
            { UserId = p.UserId, PatientId = granted, CanRead = true, CanWrite = false });
        await h.Db.SaveChangesAsync();

        Assert.True(await h.Guard.CanAccessAsync(p.UserId, granted, PatientAccessLevel.Read, default));
        Assert.False(await h.Guard.CanAccessAsync(p.UserId, granted, PatientAccessLevel.Write, default));
        Assert.False(await h.Guard.CanAccessAsync(p.UserId, other, PatientAccessLevel.Read, default));
    }

    [Fact]
    public async Task Grants_are_void_when_the_user_loses_agent_permission()
    {
        using var h = new Harness();
        var user = h.AddUser(canUseAgent: false);
        var patient = Guid.NewGuid();
        h.Db.UserPatientAccesses.Add(new UserPatientAccess { UserId = user.Id, PatientId = patient, CanRead = true });
        await h.Db.SaveChangesAsync();

        Assert.False(await h.Guard.CanAccessAsync(user.Id, patient, PatientAccessLevel.Read, default));
    }
}

public class SensitiveConfirmationTests
{
    [Fact]
    public async Task Code_confirms_once_only_for_the_same_session_and_user()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var s = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);

        var code = await h.Confirmations.RequestAsync(s.Id, p.UserId, "patient.delete", "Excluir paciente X", default);

        Assert.Null(await h.Confirmations.TryConfirmAsync(s.Id, Guid.NewGuid(), code, default)); // outro usuário
        Assert.Null(await h.Confirmations.TryConfirmAsync(s.Id, p.UserId, "000000", default));   // código errado
        var ok = await h.Confirmations.TryConfirmAsync(s.Id, p.UserId, code, default);
        Assert.Equal("patient.delete", ok?.Operation);
        Assert.Null(await h.Confirmations.TryConfirmAsync(s.Id, p.UserId, code, default));       // uso único
    }

    [Fact]
    public async Task Code_expires()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var s = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);
        var code = await h.Confirmations.RequestAsync(s.Id, p.UserId, "patient.delete", "x", default);

        h.Time.Advance(TimeSpan.FromMinutes(h.SessionOpts.ConfirmationTtlMinutes + 1));

        Assert.Null(await h.Confirmations.TryConfirmAsync(s.Id, p.UserId, code, default));
    }

    [Fact]
    public async Task A_new_request_invalidates_the_previous_pending_code()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var s = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);
        var first = await h.Confirmations.RequestAsync(s.Id, p.UserId, "op.a", "a", default);
        var second = await h.Confirmations.RequestAsync(s.Id, p.UserId, "op.b", "b", default);

        if (first != second)
            Assert.Null(await h.Confirmations.TryConfirmAsync(s.Id, p.UserId, first, default));
        Assert.Equal("op.b", (await h.Confirmations.TryConfirmAsync(s.Id, p.UserId, second, default))?.Operation);
    }

    [Fact]
    public async Task Confirmation_cannot_be_requested_for_someone_elses_session()
    {
        using var h = new Harness();
        var p = h.Authorize();
        var s = await h.Sessions.GetOrCreateAsync(p.Id, p.UserId, default);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            h.Confirmations.RequestAsync(s.Id, Guid.NewGuid(), "op", "x", default));
    }
}

public class PhoneNumberNormalizerTests
{
    [Theory]
    [InlineData("+55 (11) 99999-8888", "+5511999998888")]
    [InlineData("11999998888", "+5511999998888")]
    [InlineData("(11) 3333-4444", "+551133334444")]
    [InlineData("5511999998888", "+5511999998888")]
    [InlineData("005511999998888", "+5511999998888")]
    [InlineData("+1 415 555 2671", "+14155552671")]
    public void Normalizes_to_e164(string input, string expected) =>
        Assert.Equal(expected, PhoneNumberNormalizer.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("123")]
    [InlineData("+0123456789")]
    [InlineData("11+999998888")]
    [InlineData("+55119999988881234")]
    public void Rejects_invalid_numbers(string? input) => Assert.Null(PhoneNumberNormalizer.Normalize(input));

    [Theory]
    [InlineData("5511999998888@s.whatsapp.net", "+5511999998888")]
    [InlineData("5511999998888:7@s.whatsapp.net", "+5511999998888")]
    [InlineData("5511999998888@c.us", "+5511999998888")]
    [InlineData("120363000000@g.us", null)]
    [InlineData("123@lid", null)]
    [InlineData("status@broadcast", null)]
    [InlineData("5511999998888", null)]
    [InlineData(null, null)]
    public void Parses_whatsapp_jids(string? jid, string? expected) =>
        Assert.Equal(expected, PhoneNumberNormalizer.FromJid(jid));

    [Fact]
    public void Brazilian_variants_cover_both_forms_of_the_same_line()
    {
        Assert.Contains("+551199998888", PhoneNumberNormalizer.LookupVariants("+5511999998888"));
        Assert.Contains("+5511999998888", PhoneNumberNormalizer.LookupVariants("+551199998888"));
        Assert.Single(PhoneNumberNormalizer.LookupVariants("+14155552671"));
    }

    [Fact]
    public void Mask_hides_the_middle_digits() =>
        Assert.Equal("+55*******8888", PhoneNumberNormalizer.Mask("+5511999998888"));
}
