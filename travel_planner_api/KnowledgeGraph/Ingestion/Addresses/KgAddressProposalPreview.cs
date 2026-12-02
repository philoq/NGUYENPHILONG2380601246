using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;
using TravelPlannerAPI.DTOs;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record AddressProposalAssessment(string Group,string[] Reasons);
public sealed record AddressProposalItem(int CatalogId,string Name,Guid RunId,string Group,string[] Reasons,
    string? CurrentAddress,string? CurrentHouseNumber,string? CurrentStreet,string VerificationScope,
    AddressSourceFact? Proposed,AddressSourceFact[] Sources,DateTime CreatedAt,DateTime ExpiresAt,string CatalogRevision);
public sealed record AddressProposalSummary(string Policy,DateTime CheckedAt,int Total,Dictionary<string,int> Counts,List<AddressProposalItem> Items,bool AutomaticWrite=false);
public sealed record AddressProposalForm(int CatalogId,int LocationId,string Revision,Guid RunId,string Policy,CatalogDraft Before,CatalogDraft Draft,
    AddressSourceFact Source,bool AddressPreserved,string ReviewNote,DateTime ExpiresAt,bool BranchConfirmationRequired=false);
public sealed partial class KgAddressDiscovery
{
    public const string ProposalPolicy="kg6516-address-preview-v1";
    public static bool MatchesAppliedProposal(LocationCatalogEntry entry,KgAddressDiscoveryRun row,KgAddressDiscoveryBody body,LocationCatalogAudit audit,DateTime? latestEdit)
    {
        if(audit.Action!="address_source_prefill" || audit.EntryId!=entry.Id || row.CatalogId!=entry.Id ||
            entry.CityKey!="dalat" || !entry.IsActive || entry.Status is not ("pending" or "approved") ||
            audit.CreatedAt<row.CreatedAt || latestEdit>audit.CreatedAt || audit.ActorId<=0)return false;
        try
        {
            var proof=JsonSerializer.Deserialize<JsonElement>(audit.Before??"{}");
            if(!proof.TryGetProperty("RunId",out var id) || id.GetGuid()!=row.Id ||
                !proof.TryGetProperty("Policy",out var policy) || policy.GetString()!=ProposalPolicy ||
                !proof.TryGetProperty("Revision",out var revision) || revision.GetString()!=row.CatalogRevision ||
                !proof.TryGetProperty("SourceConfirmed",out var confirmed) || confirmed.ValueKind!=JsonValueKind.True ||
                !proof.TryGetProperty("Source",out var source) || !source.TryGetProperty("Url",out var url) ||
                !source.TryGetProperty("DocumentHash",out var hash) || !body.Sources.Any(s=>s.Role=="reported_address" && s.Url==url.GetString() && s.DocumentHash==hash.GetString()))return false;
            var after=JsonSerializer.Deserialize<JsonElement>(audit.After??"{}");
            if(!after.TryGetProperty("Draft",out var saved))return false;
            var draft=saved.Deserialize<CatalogDraft>();
            if(draft?.Aliases==null)return false;
            var current=LocationCatalogService.Draft(entry);
            draft.Aliases=draft.Aliases.OrderBy(a=>a,StringComparer.Ordinal).ToArray();
            current.Aliases=current.Aliases.OrderBy(a=>a,StringComparer.Ordinal).ToArray();
            return JsonSerializer.Serialize(draft)==JsonSerializer.Serialize(current);
        }
        catch(Exception ex)when(ex is JsonException or InvalidOperationException or FormatException){return false;}
    }
    // This is review triage, not an approval or a replacement for the source's effective date.
    public static AddressProposalAssessment AssessProposal(LocationCatalogEntry entry,KgAddressDiscoveryBody body,string? house,string? street)
    {
        var corroboration=AddressReviewCorroboration.Resolve(body);body=corroboration.Body;
        if(body.Reasons.Contains("branch_identity_requires_review") || body.Sources.Any(s=>s.IdentityScope=="branch_candidate"))return new("held",["branch_identity_requires_review"]);
        if(body.Reasons.Contains("historical_address_requires_current_source") || body.Sources.Any(s=>s.PublishedOn is {} date && date<DateOnly.FromDateTime(s.FetchedAt).AddYears(-1)))return new("held",["historical_address_requires_current_source"]);
        var facts=body.Sources.Where(s=>s.Role=="reported_address" && !string.IsNullOrWhiteSpace(s.Address) && !string.IsNullOrWhiteSpace(s.Street)).ToArray();
        if(facts.Length==0)return new("missing",[body.Sources.Length==0?"no_address_fact":"address_role_unconfirmed"]);
        if(Assess(facts,body.PhotonStreet) is "source_conflict" or "photon_conflict")return new("held",["address_conflict"]);
        if(facts.Any(s=>!string.IsNullOrWhiteSpace(street) && !KgSupplementDifferences.Equal("photon.street",street,s.Street) ||
            !string.IsNullOrWhiteSpace(house) && s.HouseNumber!=null && !KgSupplementDifferences.Equal("photon.housenumber",house,s.HouseNumber)))
            return new("held",["existing_component_conflict"]);
        // A lake/attraction name in an address label is not automatically a street name.
        if(facts.Any(s=>PlaceNameSearch.Key(s.Street).StartsWith("ho",StringComparison.Ordinal) &&
            System.Text.RegularExpressions.Regex.IsMatch(s.Street.Trim(),@"^hồ\s",System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            return new("held",["address_role_needs_review"]);
        if(entry.VerificationScope=="name_address" && !string.IsNullOrWhiteSpace(entry.Location.Address) && string.IsNullOrWhiteSpace(street) &&
            facts.Any(s=>!PlaceNameSearch.Key(entry.Location.Address).Contains(PlaceNameSearch.Key(s.Street),StringComparison.Ordinal)))
            return new("held",["reviewed_address_difference"]);
        var gaps=string.IsNullOrWhiteSpace(entry.Location.Address) || entry.VerificationScope!="name_address" ||
            entry.Kind is "hotel" or "restaurant" or "cafe" && string.IsNullOrWhiteSpace(street);
        if(!gaps)return new("covered",["address_already_covered"]);
        return new("review",new[]{"human_source_review_required",facts.Select(s=>s.PublisherGroup??s.Provider).Distinct().Count()==1?"single_publisher":"publishers_not_proven_independent"}.Concat(corroboration.Notes).ToArray());
    }
    public async Task<AddressProposalSummary> ProposalPreview(CancellationToken ct=default)
    {
        access.RequireEditor();var profile=registry.Read();var now=Now;
        var all=kg.AddressDiscoveryRuns.AsNoTracking();
        var rows=await all.Where(r=>r.Id==all.Where(other=>other.CatalogId==r.CatalogId).OrderByDescending(other=>other.CreatedAt).ThenByDescending(other=>other.Id).Select(other=>other.Id).First())
            .OrderBy(r=>r.CatalogId).Take(201).ToArrayAsync(ct);
        if(rows.Length>200)throw new InvalidOperationException("Cần phân vùng trước khi vượt 200 hồ sơ xem trước.");
        var ids=rows.Select(r=>r.CatalogId).ToArray();
        var entries=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).Where(e=>ids.Contains(e.Id)).ToDictionaryAsync(e=>e.Id,ct);
        var audits=db.LocationCatalogAudits.AsNoTracking();
        var applied=await audits.Where(a=>a.EntryId!=null && ids.Contains(a.EntryId.Value) && a.Action=="address_source_prefill" &&
            a.Id==audits.Where(other=>other.EntryId==a.EntryId && other.Action=="address_source_prefill").OrderByDescending(other=>other.CreatedAt).ThenByDescending(other=>other.Id).Select(other=>other.Id).First()).ToDictionaryAsync(a=>a.EntryId!.Value,ct);
        var latestEdits=await audits.Where(a=>a.EntryId!=null && ids.Contains(a.EntryId.Value) && a.Action=="edit_pending")
            .GroupBy(a=>a.EntryId!.Value).Select(g=>new{Id=g.Key,At=g.Max(a=>a.CreatedAt)}).ToDictionaryAsync(a=>a.Id,a=>a.At,ct);
        var approvedReader=new KgApprovedPlaceFields(kg,previews,new KgSupplementReview(kg,db,access,previews,config,clock),config,clock);
        var effective=await approvedReader.Resolve(entries.Values.Where(e=>e.Status=="approved" && e.IsActive),ct);
        var items=new List<AddressProposalItem>();
        foreach(var row in rows)
        {
            if(KgOntology.Hash(row.PayloadJson)!=row.PayloadHash)throw new InvalidDataException("Biên bản nguồn không khớp hash.");
            var body=JsonSerializer.Deserialize<KgAddressDiscoveryBody>(row.PayloadJson)!;
            entries.TryGetValue(row.CatalogId,out var entry);
            var sourceReasons=new List<string>();
            if(!Enabled)sourceReasons.Add("discovery_disabled");
            if(row.ExpiresAt<=now)sourceReasons.Add("source_read_expired");
            if(body.RegistryHash!=profile.Hash || body.Policy!=Policy || body.Parser!=AddressSourceParser.Version)sourceReasons.Add("source_configuration_changed");
            if(!body.Sources.All(s=>profile.Sources.Any(def=>def.Id==s.Provider && AddressSourceRegistry.Owns(def,s.Url))))sourceReasons.Add("source_permission_changed");
            var available=sourceReasons.Count==0 && row.CreatedAt<=now &&
                entry is {Status:"approved",IsActive:true,CityKey:"dalat"} && entry.Revision==row.CatalogRevision &&
                body.Sources.All(s=>profile.Sources.Any(def=>def.Id==s.Provider && AddressSourceRegistry.Owns(def,s.Url)));
            if(available && body.PhotonRunId is Guid photon)
            {
                available=JsonSerializer.SerializeToElement(await staging.Read(photon,ct)).GetProperty("Readable").GetBoolean();
                if(!available)sourceReasons.Add("source_permission_changed");
            }
            if(available)available=body.TargetHash==KgOntology.HashJson(await previews.Target(row.CatalogId,ct));
            var house=effective.TryGetValue(row.CatalogId,out var fields)?fields.HouseNumber:entry?.HouseNumber;
            var street=fields?.Street??entry?.Street;
            var wasApplied=entry!=null && applied.TryGetValue(row.CatalogId,out var audit) &&
                MatchesAppliedProposal(entry,row,body,audit,latestEdits.TryGetValue(row.CatalogId,out var lastEdit)?lastEdit:null);
            var assessment=wasApplied?new AddressProposalAssessment("applied",new[]{entry!.Status=="approved"?"applied_approved":"applied_pending_review","application_history_not_source_validity"}.Concat(sourceReasons).ToArray()):
                available?AssessProposal(entry!,body,house,street):new AddressProposalAssessment("unavailable",sourceReasons.Count>0?sourceReasons.ToArray():["catalog_or_target_changed"]);
            var sources=available && !wasApplied?body.Sources:[];
            // Stable choice only after all address facts passed conflict checks; alternatives remain visible.
            var proposed=assessment.Group=="review"?AddressReviewCorroboration.Resolve(body).Body.Sources.Where(s=>s.Role=="reported_address").OrderByDescending(s=>s.Url==entry!.SourceUrl).ThenBy(s=>s.Url,StringComparer.Ordinal).First():null;
            items.Add(new(row.CatalogId,entry?.Location.Name??$"Danh mục #{row.CatalogId}",row.Id,assessment.Group,assessment.Reasons,
                entry?.Location.Address,house,street,entry?.VerificationScope??"",proposed,sources,row.CreatedAt,row.ExpiresAt,row.CatalogRevision));
        }
        return new(ProposalPolicy,now,items.Count,items.GroupBy(i=>i.Group).ToDictionary(g=>g.Key,g=>g.Count()),items);
    }
    public static CatalogDraft PrefillAddress(LocationCatalogEntry entry,AddressSourceFact source,DateOnly reviewedOn,out bool preserved)
    {
        var draft=LocationCatalogService.Draft(entry);
        var containsStreet=PlaceNameSearch.Key(draft.Address).Contains(PlaceNameSearch.Key(source.Street),StringComparison.Ordinal);
        var containsHouse=source.HouseNumber==null || System.Text.RegularExpressions.Regex.IsMatch(draft.Address,
            @"^\s*"+System.Text.RegularExpressions.Regex.Escape(source.HouseNumber)+@"(?=\s|,|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        preserved=containsStreet && containsHouse;
        if(!preserved)draft.Address=source.Address;
        if(string.IsNullOrWhiteSpace(draft.HouseNumber))draft.HouseNumber=source.HouseNumber;
        if(string.IsNullOrWhiteSpace(draft.Street))draft.Street=source.Street;
        draft.SourceUrl=source.Url;draft.SourceReviewedOn=reviewedOn;draft.VerificationScope="name_address";
        return draft;
    }
    public async Task<AddressProposalForm> ProposalForm(Guid runId,CancellationToken ct=default)
    {
        access.RequireEditor();
        var summary=await ProposalPreview(ct);
        var item=summary.Items.SingleOrDefault(i=>i.RunId==runId);
        if(item is not {Group:"review",Proposed:not null})throw new InvalidOperationException("Đề xuất không còn đủ điều kiện nạp; tổng hợp lại bằng chứng mới nhất.");
        var entry=await db.LocationCatalogEntries.AsNoTracking().Include(e=>e.Location).Include(e=>e.Aliases).SingleAsync(e=>e.Id==item.CatalogId,ct);
        if(entry.Revision!=item.CatalogRevision)throw new DbUpdateConcurrencyException("Danh mục đã đổi; tổng hợp lại trước khi nạp.");
        var draft=PrefillAddress(entry,item.Proposed,DateOnly.FromDateTime(Now),out var preserved);
        var note=$"Đối chiếu địa chỉ từ {item.Proposed.Url}; biên bản nguồn {runId}; {ProposalPolicy}. Không xác nhận tọa độ/cổng vào/giờ/giá.";
        return new(entry.Id,entry.LocationId,entry.Revision,runId,ProposalPolicy,LocationCatalogService.Draft(entry),draft,item.Proposed,preserved,note,item.ExpiresAt,item.Reasons.Contains("branch_listing_corroborated"));
    }
}
