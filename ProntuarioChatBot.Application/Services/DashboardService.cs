namespace ProntuarioChatBot.Application.Services;

public sealed class DashboardService(IDashboardRepository dashboard, TimeProvider time)
{
    public Task<DashboardData> GetAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var localNow = AppTime.ToLocal(now);
        return dashboard.GetAsync(now, now.AddDays(-30), new DateTime(localNow.Year, localNow.Month, 1), ct);
    }

    public Task<SystemCounts> GetSystemCountsAsync(CancellationToken ct = default) => dashboard.GetSystemCountsAsync(ct);
}
