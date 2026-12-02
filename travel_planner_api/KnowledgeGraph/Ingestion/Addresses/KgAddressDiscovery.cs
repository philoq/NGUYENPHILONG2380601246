using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed class KgAddressDiscoveryRun
{
    public Guid Id{get;set;}=Guid.NewGuid();
    public int CatalogId{get;set;}
    public string CatalogRevision{get;set;}="";
    public int ActorId{get;set;}
    public DateTime CreatedAt{get;set;}
    public DateTime ExpiresAt{get;set;}
    public string State{get;set;}="";
    public string PayloadJson{get;set;}="";
    public string PayloadHash{get;set;}="";
}
public sealed record KgAddressDiscoveryBody(string Policy,string Parser,string Name,string TargetHash,Guid? PhotonRunId,string? PhotonStreet,AddressSourceFact[] Sources,string[] Reasons,
    string? RegistryHash=null,int Attempt=1,DateTime? RetryAt=null,AddressSourceObservation[]? Fetches=null);
public sealed record KgAddressDiscoveryRequest(int[]? CatalogIds=null,int Limit=3,int[]? ExcludeCatalogIds=null);
public sealed partial class KgAddressDiscovery(TravelPlannerDbContext db,KnowledgeGraphDbContext kg,CatalogAccess access,
    AddressSourceClient client,KgOsmSupplement previews,KgSupplementStaging staging,IConfiguration config,TimeProvider? clock=null)
{
    public const string Policy="kg6515-configured-address-discovery-v1";
    static readonly SemaphoreSlim Gate=new(1,1);
    DateTime Now=>(clock??TimeProvider.System).GetUtcNow().UtcDateTime;
    bool Enabled=>config.GetValue("KnowledgeGraph:AddressDiscovery:Enabled",false);
    public static string Assess(AddressSourceFact[] sources,string? photonStreet)
    {
        if(sources.Length==0)return "source_unavailable";
        // A route description cannot vote on the postal/contact address of the place.
        sources=sources.Where(s=>s.Role=="reported_address").ToArray();
        if(sources.Length==0)return "address_role_unconfirmed";
        var streets=new List<string>();
        foreach(var source in sources)if(!streets.Any(street=>KgSupplementDifferences.Equal("photon.street",street,source.Street)))streets.Add(source.Street);
        var houses=sources.Where(s=>s.HouseNumber!=null).Select(s=>s.HouseNumber!).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(streets.Count>1 || houses.Length>1)return "source_conflict";
        if(photonStreet==null)return "missing_photon_proposal";
        if(!KgSupplementDifferences.Equal("photon.street",streets[0],photonStreet))return "photon_conflict";
        return sources.Select(s=>s.PublisherGroup??s.Provider).Distinct().Count()<2?"single_publisher":"corroborated_proposal";
    }
    public async Task<object> Run(KgAddressDiscoveryRequest request,CancellationToken ct=default)
    {
        access.RequireEditor();if(!Enabled)throw new InvalidOperationException("Tự tìm nguồn đang tắt.");
        if(request.Limit is <1 or >3 || request.CatalogIds is {Length:0 or >3} || request.CatalogIds?.Any(id=>id<=0)==true || request.CatalogIds?.Distinct().Count()!=request.CatalogIds?.Length)throw new ArgumentException("Mỗi lô chọn từ 1 đến 3 mã danh mục hợp lệ, không trùng.");
        if(request.ExcludeCatalogIds is {Length:>10} || request.ExcludeCatalogIds?.Any(id=>id<=0)==true || request.CatalogIds?.Any(id=>request.ExcludeCatalogIds?.Contains(id)==true)==true)throw new ArgumentException("Danh sách đã xử lý trong lượt không hợp lệ.");
        var profile=registry.Read();
        if(!await Gate.WaitAsync(0,ct))throw new InvalidOperationException("Đang có lượt tìm nguồn; chờ hoàn tất.");
        var results=new List<object>();
        try
        {
            if(kg.Database.IsSqlServer())
            {
                await kg.Database.OpenConnectionAsync(ct);
                try{await kg.Database.ExecuteSqlRawAsync("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'TravelPlanner:KG:AddressDiscovery',@LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=0; IF @r<0 THROW 51000,'Address discovery busy.',1;",ct);}
                catch{await kg.Database.CloseConnectionAsync();throw;}
            }
            var ids=request.CatalogIds??(await Candidates(profile,ct)).Where(c=>c.Due && request.ExcludeCatalogIds?.Contains(c.CatalogId)!=true).Take(request.Limit).Select(c=>c.CatalogId).ToArray();
            if(ids.Length>request.Limit)throw new ArgumentException("Danh sách vượt giới hạn lô.");
            var entries=await db.LocationCatalogEntries.AsNoTracking().Where(e=>ids.Contains(e.Id) && e.Status=="approved" && e.IsActive && e.CityKey=="dalat").ToDictionaryAsync(e=>e.Id,ct);
            if(entries.Count!=ids.Length)throw new ArgumentException("Chỉ tìm nguồn cho địa điểm Đà Lạt đã duyệt đang hoạt động.");
            foreach(var id in ids)
            {
                var target=await previews.Target(id,ct);var now=Now;
                // Five-minute reuse includes failures; repeated clicks cannot hammer the sources.
                var recent=await kg.AddressDiscoveryRuns.AsNoTracking().Where(r=>r.CatalogId==id && r.CatalogRevision==target.CatalogRevision).OrderByDescending(r=>r.CreatedAt).ThenByDescending(r=>r.Id).FirstOrDefaultAsync(ct);
                var recentBody=recent==null?null:JsonSerializer.Deserialize<KgAddressDiscoveryBody>(recent.PayloadJson);
                var sameContext=recent!=null && recent.ExpiresAt>now && recentBody?.Policy==Policy && recentBody.RegistryHash==profile.Hash && recentBody.Parser==AddressSourceParser.Version && recentBody.TargetHash==KgOntology.HashJson(target);
                if(sameContext && (recentBody!.RetryAt==null && recent!.CreatedAt>now.AddMinutes(-5) || recentBody!.RetryAt>now))
                {
                    if(recent!.PayloadHash!=KgOntology.Hash(recent.PayloadJson))throw new InvalidDataException("Biên bản không khớp hash.");
                    results.Add(new{recent.Id,recent.CatalogId,recent.State,Reused=true});continue;
                }
                var attempt=sameContext && recentBody!.RetryAt<=now && recentBody.Attempt<profile.MaxAttempts?recentBody.Attempt+1:1;
                string? photonStreet=null;var reasons=new List<string>();
                var latest=await kg.SupplementRuns.AsNoTracking().Where(r=>r.CatalogId==id && r.CatalogRevision==target.CatalogRevision).OrderByDescending(r=>r.CreatedAt).FirstOrDefaultAsync(ct);
                if(latest!=null)
                {
                    var saved=JsonSerializer.SerializeToElement(await staging.Read(latest.Id,ct));
                    if(saved.GetProperty("Readable").GetBoolean())
                    {
                        var body=saved.GetProperty("Report").Deserialize<KgSupplementRunBody>()!;
                        var proposals=saved.GetProperty("Proposals").EnumerateArray().ToArray();
                        if(KgOntology.HashJson(body.Snapshot.Target)==KgOntology.HashJson(target) && proposals.Length==1 && proposals[0].GetProperty("State").GetString()=="pending_review")
                            photonStreet=proposals[0].GetProperty("Body").Deserialize<KgSupplementProposalBody>()!.Candidate.Source.Street;
                    }
                }
                var collected=await AddressSourceCollectionRunner.Collect(target,entries[id].SourceUrl,profile,registry,client,ct);
                var sources=collected.Sources;reasons.AddRange(collected.Reasons);
                var reviewEvidence=AddressReviewCorroboration.Resolve(new(Policy,AddressSourceParser.Version,target.Name,KgOntology.HashJson(target),photonStreet==null?null:latest?.Id,photonStreet,sources,reasons.ToArray()));
                reasons.AddRange(reviewEvidence.Notes);
                var current=await previews.Target(id,ct);
                var same=KgOntology.HashJson(current)==KgOntology.HashJson(target);
                var state=same?Assess(reviewEvidence.Body.Sources,photonStreet):"stale_target";
                var retryTimes=collected.Fetches.Where(f=>f.RetryAt!=null).Select(f=>f.RetryAt!.Value).ToArray();
                DateTime? retryAt=retryTimes.Length>0 && attempt<profile.MaxAttempts?new[]{retryTimes.Max(),Now.AddSeconds(30*Math.Pow(2,attempt-1))}.Max():null;
                if(retryAt!=null && sources.Length==0)state="retry";
                if(retryTimes.Length>0 && attempt>=profile.MaxAttempts)reasons.Add("retry_limit_reached");
                if(registry.Read().Hash!=profile.Hash){state="stale_registry";retryAt=null;reasons.Add("registry_changed");}
                reasons.Add("fetch_date_not_effective_date");reasons.Add("no_automatic_write_or_publication");
                reasons.Add("reported_address_not_confirmed_contact_or_entrance");
                if(sources.Any(s=>s.Role=="approach_road_reference"))reasons.Add("approach_reference_does_not_resolve_address_conflict");
                var payload=JsonSerializer.Serialize(new KgAddressDiscoveryBody(Policy,AddressSourceParser.Version,target.Name,KgOntology.HashJson(target),photonStreet==null?null:latest?.Id,photonStreet,sources,reasons.Distinct().ToArray(),profile.Hash,attempt,retryAt,collected.Fetches));
                var row=new KgAddressDiscoveryRun{CatalogId=id,CatalogRevision=target.CatalogRevision,ActorId=access.UserId,CreatedAt=Now,ExpiresAt=Now.AddDays(7),State=state,PayloadJson=payload,PayloadHash=KgOntology.Hash(payload)};
                kg.AddressDiscoveryRuns.Add(row);await kg.SaveChangesAsync(ct);results.Add(new{row.Id,row.CatalogId,row.State,Reused=false});
            }
            var remaining=await Candidates(profile,ct);
            return new{Policy,RegistryHash=profile.Hash,Processed=results.Count,Results=results,RemainingDue=remaining.Count(c=>c.Due),Waiting=remaining.Count(c=>c.Supported && !c.Due),AutomaticWrite=false};
        }
        finally
        {
            try
            {
                if(kg.Database.IsSqlServer() && kg.Database.GetDbConnection().State==System.Data.ConnectionState.Open)
                {
                    try{await kg.Database.ExecuteSqlRawAsync("EXEC sys.sp_releaseapplock @Resource=N'TravelPlanner:KG:AddressDiscovery',@LockOwner=N'Session';",CancellationToken.None);}
                    finally{await kg.Database.CloseConnectionAsync();}
                }
            }
            finally{Gate.Release();}
        }
    }
    public async Task<object> History(int page=1,CancellationToken ct=default,bool history=false)
    {
        access.RequireEditor();if(page is <1 or >1000)throw new ArgumentException("Trang không hợp lệ.");
        var all=kg.AddressDiscoveryRuns.AsNoTracking();
        // Pick the newest run per place before pagination; never fall back to an older readable run.
        var query=history?all:all.Where(r=>r.Id==all.Where(other=>other.CatalogId==r.CatalogId).OrderByDescending(other=>other.CreatedAt).ThenByDescending(other=>other.Id).Select(other=>other.Id).First());
        var rows=await query.OrderByDescending(r=>r.CreatedAt).ThenByDescending(r=>r.Id).Skip((page-1)*10).Take(10).ToArrayAsync(ct);
        var ids=rows.Select(r=>r.CatalogId).Distinct().ToArray();var revisions=await db.LocationCatalogEntries.AsNoTracking().Where(e=>ids.Contains(e.Id)).ToDictionaryAsync(e=>e.Id,e=>e.Revision,ct);
        var items=new List<object>();var profile=registry.Read();
        foreach(var r in rows)
        {
            if(KgOntology.Hash(r.PayloadJson)!=r.PayloadHash)throw new InvalidDataException("Bằng chứng tìm nguồn không khớp hash.");
            var readable=Enabled && r.ExpiresAt>Now;var current=revisions.TryGetValue(r.CatalogId,out var revision) && revision==r.CatalogRevision;
            var body=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(r.PayloadJson)!;
            readable=readable && body.Sources.All(s=>profile.Sources.Any(definition=>definition.Id==s.Provider && AddressSourceRegistry.Owns(definition,s.Url)));
            if(readable && body.PhotonRunId is Guid photonRun)
                readable=JsonSerializer.SerializeToElement(await staging.Read(photonRun,ct)).GetProperty("Readable").GetBoolean();
            if(current)
            {
                try{current=KgOntology.HashJson(await previews.Target(r.CatalogId,ct))==body.TargetHash;}
                catch(KeyNotFoundException){current=false;}
            }
            items.Add(new{r.Id,r.CatalogId,r.CreatedAt,r.ExpiresAt,r.State,Readable=readable,Current=current,Body=readable?body:null});
        }
        return new{Page=page,Total=await query.CountAsync(ct),TotalRuns=await all.CountAsync(ct),CurrentPlaces=await all.Select(r=>r.CatalogId).Distinct().CountAsync(ct),History=history,Enabled,Policy,Items=items};
    }
}
public sealed partial class KnowledgeGraphDbContext
{
    public DbSet<KgAddressDiscoveryRun> AddressDiscoveryRuns=>Set<KgAddressDiscoveryRun>();
    internal static void ConfigureAddressDiscovery(ModelBuilder m)=>m.Entity<KgAddressDiscoveryRun>(b=>{
        b.ToTable("KgAddressDiscoveryRuns",t=>{t.HasTrigger("TR_KgAddressDiscoveryRuns_Immutable");t.HasCheckConstraint("CK_KgAddressDiscoveryRuns_Json","ISJSON([PayloadJson])=1");});b.HasKey(r=>r.Id);
        b.Property(r=>r.CatalogRevision).HasMaxLength(64);b.Property(r=>r.State).HasMaxLength(40);b.Property(r=>r.PayloadHash).HasMaxLength(64);b.Property(r=>r.PayloadJson).HasColumnType("nvarchar(max)");
        b.HasIndex(r=>new{r.CatalogId,r.CreatedAt});
    });
    static void ValidateAddressDiscovery(object entity,EntityState state)
    {
        if(entity is not KgAddressDiscoveryRun r)return;
        if(state is EntityState.Modified or EntityState.Deleted)throw new InvalidOperationException("Lịch sử tìm nguồn không được sửa hoặc xóa.");
        var body=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(r.PayloadJson);
        if(r.ActorId<=0 || r.CatalogId<=0 || r.CatalogRevision.Length!=32 || r.ExpiresAt<=r.CreatedAt || r.PayloadJson.Length>20000 || r.PayloadHash!=KgOntology.Hash(r.PayloadJson) || body?.Policy!=KgAddressDiscovery.Policy || body.TargetHash.Length!=64 || body.RegistryHash?.Length!=64 || body.Attempt is <1 or >3 || body.Fetches?.Length>24 || body.Sources.Length>12 ||
            r.State is not ("source_unavailable" or "source_conflict" or "missing_photon_proposal" or "photon_conflict" or "single_publisher" or "corroborated_proposal" or "stale_target" or "address_role_unconfirmed" or "retry" or "stale_registry") ||
            body.Sources.Any(s=>!AddressSourceClient.Allowed(s.Url) || s.DocumentHash.Length!=64 || s.Address.Length>400 || s.FetchedAt>r.CreatedAt || s.Role is not ("reported_address" or "approach_road_reference")))throw new ArgumentException("Bằng chứng tìm nguồn không hợp lệ.");
    }
}
