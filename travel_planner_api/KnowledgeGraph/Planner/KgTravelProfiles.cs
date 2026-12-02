using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record TravelExperienceProfile(int CatalogId,string Name,string SourceUrl,string Locator,DateTimeOffset CheckedAt,
    string SourceFact,string Activity,string Advice,string[] Tags,int MinMinutes,int MaxMinutes,int DefaultMinutes);
public sealed class KgTravelProfiles(KnowledgeGraphDbContext kg,TravelPlannerDbContext db)
{
    public const string Version="dalat-experience-pilot-20261111-v1";
    public const string Scope="reference_experience";
    public const string Assumption="Hoạt động gợi ý, nhãn trải nghiệm và thời lượng là dự trù của ứng dụng; nguồn chỉ hỗ trợ đặc điểm địa điểm, chưa xác nhận giờ, giá hoặc hoạt động ngày đi.";
    public static string ProfileHash(TravelExperienceProfile profile)=>KgOntology.Hash(JsonSerializer.Serialize(new{Version,Profile=profile},KgOperatingReview.Json));
    public static string TagLabel(string tag)=>tag switch {"nature"=>"thiên nhiên","culture"=>"văn hóa","architecture"=>"kiến trúc","history"=>"lịch sử","food"=>"ẩm thực","photography"=>"chụp ảnh","relaxation"=>"thư giãn","light_walk"=>"đi bộ nhẹ",_=>tag};
    public static bool RequestsLightWalk(string? preference)
    {
        var key = LocationCatalogService.Key(preference ?? "");
        return key.Contains("dibonhe") || key.Contains("daovenho");
    }

    // The three original lake profiles were published before the light_walk tag.
    public static bool SupportsLightWalk(TravelExperienceProfile? profile) =>
        profile != null && (profile.Tags.Contains("light_walk") || profile.CatalogId is 1 or 9 or 35);

    public static bool MatchesPreferences(string[] tags,string preference)
    {
        var key=LocationCatalogService.Key(preference);
        var terms=new Dictionary<string,string[]> { ["nature"]=["thiennhien","nature"], ["culture"]=["vanhoa","tamlinh","culture"],
            ["architecture"]=["kientruc","architecture"], ["history"]=["lichsu","history"], ["food"]=["amthuc","food"],
            ["photography"]=["chupanh","nhiepanh","photography"], ["relaxation"]=["thugian","nghingoi","relax"] };
        return tags.Any(t=>terms.TryGetValue(t,out var words) && words.Any(key.Contains));
    }
    public static TravelExperienceProfile[] Load()
    {
        using var stream=typeof(KgTravelProfiles).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.dalat-experience-profiles.json")!;
        var rows=JsonSerializer.Deserialize<TravelExperienceProfile[]>(stream,new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Validate(rows);return rows;
    }
    public static void Validate(TravelExperienceProfile[] rows)
    {
        var tags=new[]{"nature","culture","architecture","history","food","photography","relaxation","light_walk"};
        if(rows.Length is <1 or >100 || rows.Select(p=>p.CatalogId).Distinct().Count()!=rows.Length || rows.Any(p=>p.CatalogId<=0 || string.IsNullOrWhiteSpace(p.Name) ||
            p.SourceFact.Length is <10 or >300 || p.Activity.Length is <10 or >400 || p.Advice.Length>400 || string.IsNullOrWhiteSpace(p.Locator) || p.Locator.Length>255 ||
            !Uri.TryCreate(p.SourceUrl,UriKind.Absolute,out var u) || u.Scheme!="https" || u.Query!="" || u.UserInfo!="" ||
            p.Tags.Length is <1 or >4 || p.Tags.Any(t=>!tags.Contains(t)) || p.Tags.Distinct().Count()!=p.Tags.Length ||
            p.MinMinutes<15 || p.MaxMinutes>240 || p.MinMinutes>p.DefaultMinutes || p.DefaultMinutes>p.MaxMinutes))throw new InvalidDataException("Invalid travel experience profiles.");
    }
    public async Task<Dictionary<int,TravelExperienceProfile>> ForPlanning(int[] ids,CancellationToken ct=default)
    {
        if(ids.Length>100)throw new ArgumentException("Tối đa 100 danh mục trong phạm vi thí điểm.");
        var now=DateTime.UtcNow;
        var policies=await (from p in kg.Policies.AsNoTracking() join s in kg.Sources.AsNoTracking() on p.SourceId equals s.Id
            where s.SourceKey=="internal:operating-review" orderby p.RecordedAt descending select p).Take(2).ToArrayAsync(ct);
        if(policies.Length==0 || policies.Length>1 && policies[0].RecordedAt==policies[1].RecordedAt || policies[0].RecordedAt>now ||
            policies[0].Status!="approved" || !policies[0].AllowStoreMetadata || !policies[0].AllowStoreContent || !policies[0].AllowDisplay || policies[0].ExpiresAt<=now)return [];
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location).Where(c=>ids.Contains(c.Id) && c.CityKey=="dalat" && c.Kind=="attraction" && c.IsActive && c.Status=="approved").ToArrayAsync(ct);
        var result=new Dictionary<int,TravelExperienceProfile>();var references=new KgPublicReferences(kg);
        var risks=(await references.IdentityRisks(ids,ct)).Union(await references.OperationRisks(ids,ct)).ToHashSet();
        foreach(var profile in Load().Where(p=>ids.Contains(p.CatalogId)))
        {
            var entry=entries.SingleOrDefault(c=>c.Id==profile.CatalogId);
            if(entry==null || risks.Contains(entry.Id) || !DalatPlanningIdentity.SameName(profile.Name,entry.Location.Name))continue;
            var roots=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
                where b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==entry.Id select e).ToArrayAsync(ct);
            if(roots.Length!=1 || roots[0].TypeCode!="Place" || roots[0].Visibility!="public" || roots[0].Lifecycle!="active")continue;
            var hints=await references.Read(roots[0].Id,ct,serviceScope:Scope);
            if(hints.Any(h=>h.Kind=="scope" && h.Text==profile.SourceFact && h.SourceUrl==profile.SourceUrl && h.CheckedAt==profile.CheckedAt && h.ProfileHash==ProfileHash(profile)))result.Add(entry.Id,profile);
        }
        return result;
    }
}
