using Microsoft.EntityFrameworkCore;
namespace TravelPlannerAPI.KnowledgeGraph;

public static class KgPhotonPolicy
{
    public const string SourceKey="photon:osm:search:odbl";
    public const string Version="photon-editor-staging-20261112-v1";
    public const string Basis="Photon demo terms https://photon.komoot.io/ and OSM ODbL https://www.openstreetmap.org/copyright reviewed 2026-11-12. Internal editor-only snapshot/staging; attribution retained; no publication/model/embedding/training. Raw and derived preview content readable for at most 7 days (application limit, not a stated licence expiry).";
    public static async Task<KgSourcePolicy> Require(KnowledgeGraphDbContext kg,DateTime now,CancellationToken ct)
    {
        var source=await kg.Sources.AsNoTracking().SingleOrDefaultAsync(s=>s.SourceKey==SourceKey,ct)??throw new InvalidOperationException("Chưa đăng ký chính sách lưu snapshot Photon.");
        var policies=await kg.Policies.AsNoTracking().Where(p=>p.SourceId==source.Id).OrderByDescending(p=>p.RecordedAt).ThenBy(p=>p.Id).Take(2).ToArrayAsync(ct);
        var p=policies.FirstOrDefault();
        if(p==null || policies.Length>1 && policies[1].RecordedAt==p.RecordedAt || p.RecordedAt>now || p.ExpiresAt<=now || p.Version!=Version || p.RightsBasis!=Basis ||
            p.Status!="approved" || !p.AllowFetch || !p.AllowStoreMetadata || !p.AllowStoreContent || !p.AllowDisplay || p.AllowModelInference || p.AllowEmbedding || p.AllowTraining)
            throw new InvalidOperationException("Chính sách Photon chưa đủ quyền/phạm vi hoặc đã đổi; cần đối chiếu trước khi lưu/đọc staging.");
        return p;
    }
}
