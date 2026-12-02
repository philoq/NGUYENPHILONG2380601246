using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.KnowledgeGraph;

// Controlled traversal: catalog -> public canonical root -> current identity assertions -> supported evidence -> source policy.
// No raw documents, operational drafts, private trips or model-generated queries cross this boundary.
public sealed class KgPlannerCandidates(TravelPlannerDbContext db,KnowledgeGraphDbContext kg,KgTravelProfiles? profiles=null)
{
    public async Task<PlannerKnowledgeSelection> Retrieve(AiItineraryRequest input,CancellationToken ct=default)
    {
        using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromSeconds(12));
        var token=budget.Token;var now=DateTime.UtcNow;var city=LocationCatalogService.Key(input.Destination);
        var catalog=await db.LocationCatalogEntries.AsNoTracking().Include(c=>c.Location)
            .Where(c=>c.Status=="approved" && c.IsActive && c.CityKey==city && (c.Kind=="attraction" || c.Kind=="cafe"))
            .OrderBy(c=>c.Id).Take(101).ToArrayAsync(token);
        var notes=new List<string>();if(catalog.Length>100)notes.Add("Tập chọn giới hạn 100 địa điểm trong phạm vi thử nghiệm.");
        catalog=catalog.Take(100).ToArray();var ids=catalog.Select(c=>c.Id).ToArray();
        var graph=new Dictionary<int,(Guid Entity,PlannerCandidateEvidence[] Proofs,bool NameForModel)>();
        var experienceProfiles=new Dictionary<int,TravelExperienceProfile>();
        var risks=new HashSet<int>();var operationRisks=new HashSet<int>();var status="available";
        try
        {
            var links=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
                where b.LegacyTable=="LocationCatalogEntries" && ids.Contains(b.LegacyId) && e.Visibility=="public" && e.Lifecycle=="active" &&
                    (e.TypeCode=="Place" || e.TypeCode=="BusinessBranch") select new {CatalogId=b.LegacyId,b.EntityId}).Distinct().ToArrayAsync(token);
            var entityIds=links.Select(l=>l.EntityId).Distinct().ToArray();
            var proofs=await (from a in kg.Assertions.AsNoTracking()
                join target in kg.Entities.AsNoTracking() on a.ObjectId equals target.Id
                join support in kg.AssertionEvidence.AsNoTracking() on a.Id equals support.AssertionId
                join evidence in kg.Evidence.AsNoTracking() on support.EvidenceId equals evidence.Id
                join version in kg.DocumentVersions.AsNoTracking() on evidence.DocumentVersionId equals version.Id
                join document in kg.Documents.AsNoTracking() on version.DocumentId equals document.Id
                join policy in kg.Policies.AsNoTracking() on version.PolicyId equals policy.Id
                where entityIds.Contains(a.SubjectId) && a.RecordedTo==null && a.ReviewState=="validated" && a.EvidenceStatus=="supported" &&
                    a.KnowledgeClass=="sourced" && (a.PredicateCode=="NAMED_AS" || a.PredicateCode=="HAS_POSITION" || a.PredicateCode=="HAS_ADDRESS") &&
                    (!a.ValidFrom.HasValue || a.ValidFrom<=now) && (!a.ValidTo.HasValue || a.ValidTo>now) &&
                    target.Visibility=="public" && target.Lifecycle=="active" && support.Relation=="supports" &&
                    !kg.AssertionEvidence.Any(x=>x.AssertionId==a.Id && x.Relation=="refutes") &&
                    policy.SourceId==document.SourceId && policy.Status=="approved" && policy.AllowStoreMetadata && policy.AllowDisplay &&
                    version.ContentHash!="" && evidence.ContentHash!="" &&
                    (!policy.ExpiresAt.HasValue || policy.ExpiresAt>now) && (!version.RetentionDeadline.HasValue || version.RetentionDeadline>now) &&
                    !kg.Policies.Any(newer=>newer.SourceId==policy.SourceId && newer.RecordedAt>policy.RecordedAt) &&
                    !kg.Policies.Any(other=>other.SourceId==policy.SourceId && other.RecordedAt==policy.RecordedAt &&
                        (other.Status!="approved" || !other.AllowDisplay || !other.AllowStoreMetadata))
                select new {a.SubjectId,a.ObjectId,a.PredicateCode,AssertionId=a.Id,EvidenceId=evidence.Id,VersionId=version.Id,
                    version.ContentHash,document.CanonicalUrl,PolicyVersion=policy.Version,
                    ModelAllowed=policy.AllowModelInference && !kg.Policies.Any(other=>other.SourceId==policy.SourceId &&
                        other.RecordedAt==policy.RecordedAt && !other.AllowModelInference)}).Take(4001).ToArrayAsync(token);
            if(proofs.Length>4000)throw new InvalidOperationException("Vượt giới hạn bằng chứng ứng viên.");
            var nameIds=proofs.Where(p=>p.PredicateCode=="NAMED_AS").Select(p=>p.ObjectId).ToArray();
            var names=await kg.Names.AsNoTracking().Where(n=>nameIds.Contains(n.EntityId)).ToArrayAsync(token);
            risks=await new KgPublicReferences(kg).IdentityRisks(ids,token);
            operationRisks=await new KgPublicReferences(kg).OperationRisks(ids,token);
            if(profiles!=null)experienceProfiles=await profiles.ForPlanning(ids,token);
            foreach(var entry in catalog)
            {
                var bound=links.Where(l=>l.CatalogId==entry.Id).ToArray();if(bound.Length!=1)continue;
                var evidence=proofs.Where(p=>p.SubjectId==bound[0].EntityId).ToArray();
                var matchingNames=evidence.Where(p=>p.PredicateCode=="NAMED_AS" && names.Any(n=>n.EntityId==p.ObjectId &&
                    (city=="dalat"?DalatPlanningIdentity.SameName(n.Text,entry.Location.Name):PlaceNameSearch.Key(n.Text)==PlaceNameSearch.Key(entry.Location.Name)))).ToArray();
                // A mismatched/ambiguous canonical name must not be used to send the catalog name to a model.
                var distinctNames=evidence.Where(p=>p.PredicateCode=="NAMED_AS").SelectMany(p=>names.Where(n=>n.EntityId==p.ObjectId))
                    .Select(n=>city=="dalat"?DalatPlanningIdentity.NameKey(n.Text):PlaceNameSearch.Key(n.Text)).Distinct().ToArray();
                graph[entry.Id]=(bound[0].EntityId,evidence.Select(p=>new PlannerCandidateEvidence(p.AssertionId,p.PredicateCode,p.EvidenceId,p.VersionId,
                    p.ContentHash,p.CanonicalUrl,p.PolicyVersion,p.ModelAllowed)).Distinct()
                    .OrderByDescending(p=>p.Predicate=="NAMED_AS" && p.ModelAllowed).ThenBy(p=>p.AssertionId).ThenBy(p=>p.EvidenceId).Take(12).ToArray(),
                    distinctNames.Length==1 && matchingNames.Any(p=>p.ModelAllowed));
            }
        }
        catch(Exception ex) when(ex is DbException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        { status="catalog_fallback";graph.Clear();experienceProfiles.Clear();notes.Add("Chưa đọc được KG trong giới hạn thời gian; chỉ xếp hạng theo danh mục, không gửi dữ liệu nguồn tới mô hình."); }
        var pref=LocationCatalogService.Key(input.Preferences??"");var ordinal=PlaceNameSearch.DinhOrdinal(input.Preferences??"");
        var lightWalk = KgTravelProfiles.RequestsLightWalk(input.Preferences);
        var result=new List<PlannerKnowledgeCandidate>();
        foreach(var c in catalog)
        {
            var name=c.Location.Name;var number=PlaceNameSearch.DinhOrdinal(name);
            if(ordinal.HasValue && number.HasValue && number!=ordinal)continue;
            var lat=c.Location.Latitude;var lon=c.Location.Longitude;
            var located=lat.HasValue && lon.HasValue && double.IsFinite(lat.Value) && double.IsFinite(lon.Value) && lat is >=-90 and <=90 && lon is >=-180 and <=180;
            var cluster=!located?"unknown":DalatPlanningIdentity.Cluster(lat!.Value,lon!.Value);
            var risk=risks.Contains(c.Id) || catalog.Count(other=>PlaceNameSearch.Key(other.Location.Name)==PlaceNameSearch.Key(name))>1;
            var reasons=new List<string>{"Bản ghi địa điểm đã được duyệt và đang được sử dụng trong danh mục; không xác nhận tình trạng mở cửa ngày đi."};
            var score=located?20:-30;if(!located)reasons.Add("Thiếu tọa độ; chưa đủ cơ sở ước lượng di chuyển.");
            if(cluster==input.StayArea){score+=15;reasons.Add("Cùng khu vực lưu trú theo quy tắc tọa độ, chưa phải tuyến đường.");}
            if(risk){score-=100;reasons.Add("Có cảnh báo mâu thuẫn danh tính/chi nhánh; hạ ưu tiên.");}
            var operationRisk=operationRisks.Contains(c.Id);
            if(operationRisk){score-=100;reasons.Add("Có cảnh báo nguồn về tiếp đón/hoạt động chưa được giải quyết; cần xác nhận trước khi chọn, chưa tự xếp vào lịch.");}
            graph.TryGetValue(c.Id,out var facts);
            if(located && cluster=="outlying")reasons.Add("Ngoài các cụm tham quan được hỗ trợ; chưa tự đưa vào mô hình xếp lịch.");
            if(!facts.NameForModel)reasons.Add("Chưa có tên danh mục khớp duy nhất với bằng chứng nguồn công khai được phép dùng cho mô hình.");
            if(cluster is "north" or "west")reasons.Add("Cụm "+(cluster=="north"?"phía bắc":"phía tây")+" theo tọa độ dự trù; chưa xác nhận tuyến đường.");
            if(facts.Proofs?.Length>0){score+=10;reasons.Add("Có quan hệ danh tính công khai kèm bằng chứng được duyệt trong KG; không suy ra giờ hoặc giá áp dụng.");}
            var key=LocationCatalogService.Key(name);
            if(pref.Length>0 && pref.Contains(key) || ordinal.HasValue && number==ordinal){score+=60;reasons.Add("Khớp tên địa điểm được yêu cầu.");}
            var topic=c.Kind=="cafe" && (pref.Contains("caphe")||pref.Contains("amthuc")||pref.Contains("coffee")||pref.Contains("food")) ||
                (key.StartsWith("ho")||key.StartsWith("thac")) && (pref.Contains("thiennhien")||pref.Contains("nature")) ||
                (key.StartsWith("dinh")||key.StartsWith("chua")||key.Contains("thienvien")) && (pref.Contains("vanhoa")||pref.Contains("kientruc")||pref.Contains("culture"));
            experienceProfiles.TryGetValue(c.Id,out var experience);
            var tagMatch=experience!=null && KgTravelProfiles.MatchesPreferences(experience.Tags,pref);
            if(lightWalk && KgTravelProfiles.SupportsLightWalk(experience))
            {
                score+=20;
                reasons.Add("Có gợi ý đi bộ nhẹ theo hồ sơ trải nghiệm đã duyệt; chưa xác minh mặt đường hoặc độ dốc.");
            }
            else if(tagMatch){score+=20;reasons.Add("Khớp sở thích theo nhãn trải nghiệm do ứng dụng tổng hợp và duyệt; không phải phân loại do nguồn công bố.");}
            else if(topic){score+=20;reasons.Add("Gợi ý hợp sở thích theo tên/loại danh mục; đây là quy tắc gợi ý, không phải khẳng định nguồn.");}
            result.Add(new(c.Id,c.LocationId,facts.Entity==Guid.Empty?null:facts.Entity,name,c.Kind,cluster,located,risk,
                located && cluster!="outlying" && !risk && !operationRisk && facts.NameForModel,score,c.Revision,reasons.ToArray(),facts.Proofs??[],operationRisk));
        }
        var ranked=result.OrderBy(c=>c.OperationRisk).ThenBy(c=>c.IdentityRisk).ThenByDescending(c=>c.Score).ThenBy(c=>c.CatalogId).ToArray();
        var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(ranked.OrderBy(c=>c.CatalogId)))));
        return new("kg5-candidates-v3-dalat-qualifiers-clusters",status,"deterministic",DateTimeOffset.UtcNow,hash,ranked.Length,ranked,[],notes.ToArray());
    }
    public static PlannerKnowledgeSelection Explain(PlannerKnowledgeSelection selection,AiItineraryResponse plan,string method,IReadOnlyList<int>? modelOrder=null)
    {
        var ids=plan.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit" && d.PlaceId?.StartsWith("catalog:")==true)
            .Select(d=>int.TryParse(d.PlaceId![8..],out var id)?id:0).Where(id=>id>0).Distinct().ToArray();
        var unbound=plan.Days.SelectMany(d=>d.Destinations).Where(d=>d.ActivityType=="visit" && !d.LocationId.HasValue).Select(d=>d.LocationName).Distinct().ToArray();
        var explained=selection.Candidates.Select((c,index)=>{
            var steps=plan.SchedulerObservations.Where(o=>o.PlaceKey=="catalog:"+c.CatalogId ||
                !o.PlaceKey.StartsWith("catalog:") && PlaceNameSearch.Matches(o.Name,c.Name,true) &&
                selection.Candidates.Count(other=>PlaceNameSearch.Matches(o.Name,other.Name,true))==1).Select(o=>o.Step).Distinct().Take(48).ToArray();
            var timing=steps.LastOrDefault(s=>s.Code=="dropped_timing")?.Reason ?? (method=="server_revalidated"?null:plan.Warnings.FirstOrDefault(w=>w.StartsWith("Đã bỏ "+c.Name+" vì ") && w.Contains("di chuyển dự trù")));
            var verification=steps.LastOrDefault(s=>s.Code=="dropped_verification")?.Reason ?? (method=="server_revalidated"?null:plan.Warnings.FirstOrDefault(w=>w.StartsWith(c.Name+": ") && w.Contains("Đã bỏ điểm khỏi lịch")));
            var last=steps.LastOrDefault(s=>s.Code is not ("fits_window" or "selected_initially" or "already_selected" or "shifted_timing"));
            var daily=steps.Where(s=>s.Code is not ("fits_window" or "selected_initially" or "already_selected" or "shifted_timing"))
                .GroupBy(s=>s.DayNumber).Select(g=>g.Last()).ToArray();
            var decision=ids.Contains(c.CatalogId)?"scheduled":timing!=null?"dropped_timing":verification!=null?"dropped_verification":
                c.OperationRisk?"held_operation":c.IdentityRisk?"identity_caution":!c.HasCoordinates?"missing_coordinates":c.Cluster=="outlying"?"outside_scope":last?.Code??"not_selected";
            var reason=decision switch{
                "scheduled"=>"Được bộ xếp lịch đưa vào phương án hiện tại; thứ hạng không bảo đảm giờ mở cửa hoặc giá.",
                "held_operation"=>"Có cảnh báo hoạt động chưa giải quyết.","held_identity"=>"Có mâu thuẫn danh tính/chi nhánh.",
                "identity_caution"=>"Có cảnh báo danh tính/chi nhánh nên hạ ưu tiên; chưa kết luận đây là lý do duy nhất không chọn.",
                "missing_coordinates"=>"Thiếu tọa độ để dự trù di chuyển.","outside_scope"=>"Ngoài cụm tham quan đang hỗ trợ.",
                "dropped_timing"=>timing!,"dropped_verification"=>verification!,
                _=>daily.Length>0?string.Join(" ",daily.Select(s=>$"Ngày {s.DayNumber}: {s.Reason}")):"Không được chọn trong phương án này; chưa ghi nhận lý do loại cụ thể."};
            int? rank=null;
            if(c.ModelEligible && (method is "ollama_bounded_rerank" or "openrouter_bounded_rerank") && modelOrder!=null && modelOrder.Contains(c.CatalogId))rank=Array.IndexOf(modelOrder.ToArray(),c.CatalogId)+1;
            return c with{CandidateRank=index+1,ModelRank=rank,Decision=decision,DecisionReason=reason[..Math.Min(500,reason.Length)],SchedulerSteps=steps};
        }).ToArray();
        return selection with {SelectionMethod=method,SelectedCatalogIds=ids,
            Notes=selection.Notes.Concat(unbound.Length>0?new[]{"Điểm chưa liên kết ID danh mục, vẫn là gợi ý: "+string.Join(", ",unbound)}:Array.Empty<string>()).ToArray(),Candidates=selection.Candidates
                .Select(c=>explained.Single(e=>e.CatalogId==c.CatalogId))
                .Where((c,i)=>i<24 || ids.Contains(c.CatalogId) || c.Decision is "dropped_timing" or "dropped_verification").ToArray()};
    }
}
