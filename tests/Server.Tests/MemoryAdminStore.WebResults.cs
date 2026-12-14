using Ybt.Server.Admin;

namespace Server.Tests;

/// <summary>Revizyon 91: bellek içi web yarış kimliği ve sonuç deposu (dizi 1001'den, tekrar kullanılmaz — PostgreSQL dizisi gibi).</summary>
public sealed partial class MemoryAdminStore
{
    private readonly List<WebRace> _web = [];
    private readonly Dictionary<long, WebResultsUpload> _webResults = [];
    private long _nextWebId = 1001;

    /// <summary>Test: bir web kaydını "siler" (numara geri verilmez).</summary>
    public void RemoveWebRaceForTest(long webId) => Do(() => _web.RemoveAll(w => w.WebId == webId));

    public Task<WebSaveResult> SaveWebResultsAsync(long raceId, WebResultsUpload data, WebCounts counts, DateTime utc, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        int i = _web.FindIndex(w => w.RaceId == raceId);
        bool created = i < 0;
        if (created)
        {
            _web.Add(new WebRace(_nextWebId++, raceId, WebPublication.Hidden, 0, 0, 0, 0, utc, utc, null, null));
            i = _web.Count - 1;
        }
        var w = _web[i];
        if (data.Revision <= w.ResultsRevision) return new WebSaveResult(w, false, created);
        _webResults[raceId] = data;
        _web[i] = w = w with { ResultsRevision = data.Revision, Athletes = counts.Athletes, Started = counts.Started, Finished = counts.Finished, UpdatedUtc = utc, ResultsUtc = utc };
        AddAudit(audit with { Detail = $"Web {w.WebId}. " + audit.Detail });
        return new WebSaveResult(w, true, created);
    });

    public Task<IReadOnlyList<WebRace>> ListWebRacesAsync(CancellationToken ct) => Run<IReadOnlyList<WebRace>>(() => [.. _web]);

    public Task<WebRace?> GetWebRaceAsync(long webId, CancellationToken ct) => Run(() => _web.FirstOrDefault(w => w.WebId == webId));

    public Task<WebResultsUpload?> GetWebResultsAsync(long raceId, CancellationToken ct) => Run(() => _webResults.GetValueOrDefault(raceId));

    public Task<WebRace> SetWebPublicationAsync(long webId, WebPublication publication, DateTime utc, AuditEntry audit, CancellationToken ct) => Run(() =>
    {
        int i = _web.FindIndex(w => w.WebId == webId);
        if (i < 0) throw new StoreNotFoundException("Web yarış kimliği bulunamadı.");
        var w = _web[i] = _web[i] with { Publication = publication, UpdatedUtc = utc, PublishedUtc = publication == WebPublication.Hidden ? _web[i].PublishedUtc : utc };
        AddAudit(audit);
        return w;
    });
}
