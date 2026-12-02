using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.KnowledgeGraph;

public sealed record KgDecisionProof(Guid FactId,Guid EvidenceId,Guid DocumentVersionId,string DocumentHash,string Field);
public sealed record KgDecisionTarget(int CatalogId,string Revision,string Kind);
public sealed record KgDecisionItem(string ExternalId,Guid? CandidateId,int? CatalogId,string? Label,string SourceState,string Decision,string? ProposedKind,
    double? DeclaredPrecisionDegrees,string InputToken,string[] Reasons,KgDecisionTarget[] Targets,KgDecisionProof[] Proofs);
public sealed record KgDecisionPreview(string Version,string RuleHash,string Token,string? After,int Limit,KgDecisionItem[] Items,Dictionary<string,int> Counts,
    bool HasNext,string? NextCursor,string Mode="dry_run",bool PublicationEnabled=false);

public sealed class KgDecisionPolicy(KnowledgeGraphDbContext kg,KgSourceUpdates updates,KgPublicationService publication)
{
    public const string Version="kg63-proposal-policy-v1";
    public const double MaxDeclaredPrecision=0.001;
    // Explicit application proposals for observed physical POI classes; not an ontology merge or an inferred source fact.
    private static readonly string[] PlaceClasses=["Q22698","Q23397","Q131681","Q16970","Q2977","Q44613","Q34038","Q8502","Q10748583"];
    public static string RuleHash=>KgOntology.Hash(JsonSerializer.Serialize(new{Version,MaxDeclaredPrecision,PlaceClasses,PublicationEnabled=false,SupportedKind="attraction",EntityType="Place"}));
    public async Task<KgDecisionPreview> Preview(string? after=null,int limit=20,CancellationToken ct=default)
    {
        var page=await updates.Preview(after,limit,ct);var items=new List<KgDecisionItem>();
        foreach(var row in page.Items)items.Add(await Evaluate(row,ct));
        var token=KgOntology.Hash(JsonSerializer.Serialize(new{Version,RuleHash,After=after,Limit=limit,Items=items}));
        return new(Version,RuleHash,token,after,limit,items.ToArray(),items.GroupBy(i=>i.Decision).ToDictionary(g=>g.Key,g=>g.Count()),page.HasNext,page.NextCursor);
    }
    private async Task<KgDecisionItem> Evaluate(KgUpdateRow row,CancellationToken ct)
    {
        KgDecisionItem Result(string decision,string[] reasons,string? kind=null,double? precision=null,KgDecisionTarget[]? targets=null,KgDecisionProof[]? proofs=null)=>
            new(row.ExternalId,row.LatestCandidateId,row.CatalogId,row.Label,row.Status,decision,kind,precision,row.Token,reasons,targets??[],proofs??[]);
        if(row.Status=="held")return Result("blocked",row.Reasons);
        if(row.Status=="unchanged")return Result("no_change",["source_unchanged_no_catalog_action"]);
        if(row.Status=="review_changes")return Result("manual_review",row.Fields.Where(f=>f.Status!="unchanged").Select(f=>"changed_field:"+f.Field+":"+f.Status).Append("published_values_never_overwritten_by_this_policy").ToArray());
        if(row.LatestCandidateId==null)return Result("blocked",["candidate_unavailable"]);
        var snapshot=await new KgUpdateSnapshotReader(kg).Read(row.LatestCandidateId.Value,ct);
        if(snapshot.Issues.Length>0)return Result("blocked",snapshot.Issues);
        var sourcePolicy=await kg.Policies.AsNoTracking().SingleAsync(p=>p.Id==snapshot.PolicyId,ct);
        if(!sourcePolicy.AllowModelInference)return Result("blocked",["source_model_inference_forbidden"]);
        var issues=new List<string>();double? precision=null;
        var points=snapshot.Values.Where(v=>v.Field=="coordinate").ToArray();
        if(points.Length!=1)issues.Add(points.Length==0?"missing_coordinate":"multiple_coordinates");
        else
        {
            using var point=JsonDocument.Parse(points[0].Value.ValueJson);
            if(point.RootElement.TryGetProperty("precisionDegrees",out var p) && p.ValueKind==JsonValueKind.Number && p.TryGetDouble(out var number) && double.IsFinite(number) && number>0)precision=number;
            if(precision==null)issues.Add("coordinate_precision_unknown");
            else if(precision>MaxDeclaredPrecision)issues.Add("coordinate_precision_too_coarse");
        }
        var types=snapshot.Values.Where(v=>v.Field=="instance_of").Select(v=>{using var j=JsonDocument.Parse(v.Value.ValueJson);return j.RootElement.GetProperty("qid").GetString();}).ToArray();
        if(types.Length==0 || types.Any(t=>t==null || !PlaceClasses.Contains(t)))issues.Add("source_type_requires_manual_mapping");
        var proofs=snapshot.Values.Select(v=>new KgDecisionProof(v.Value.FactId,v.Value.EvidenceId,v.Value.DocumentVersionId,v.Value.DocumentHash,v.Field)).ToArray();
        if(issues.Count>0)return Result("manual_review",issues.ToArray(),precision:precision,proofs:proofs);
        var proposal=(await publication.Preview([row.LatestCandidateId.Value],ct)).Single();
        if(proposal.PublishedCatalogId.HasValue)return Result("blocked",["publication_requires_index_refresh"]);
        if(proposal.Blockers.Length>0)return Result("manual_review",["publication_preview_blocked"],precision:precision,proofs:proofs);
        if(proposal.Matches.Count>0)
        {
            var matches=proposal.Matches.Where(m=>m.CanLink && m.SameName && m.DistanceMeters is <=150 && m.Status=="approved" && !m.RequiresApproval &&
                m.ExistingDraft.Kind=="attraction" && PlaceNameSearch.CompatibleOrdinal(snapshot.Candidate.Label,m.Name)).ToArray();
            if(proposal.Matches.Count!=1 || matches.Length!=1)return Result("manual_review",["identity_match_ambiguous_or_incompatible"],precision:precision,proofs:proofs);
            var roots=await (from b in kg.LegacyBindings.AsNoTracking() join e in kg.Entities.AsNoTracking() on b.EntityId equals e.Id
                where b.LegacyTable=="LocationCatalogEntries" && b.LegacyId==matches[0].Id select e).ToArrayAsync(ct);
            if(roots.Length!=1 || roots[0].TypeCode!="Place" || roots[0].Lifecycle!="active" || roots[0].Visibility=="private")
                return Result("manual_review",["canonical_target_not_eligible"],precision:precision,proofs:proofs);
            var references=new KgPublicReferences(kg);
            if((await references.IdentityRisks([matches[0].Id],ct)).Contains(matches[0].Id) ||
                (await references.OperationRisks([matches[0].Id],ct)).Contains(matches[0].Id))
                return Result("manual_review",["canonical_target_has_unresolved_caution"],precision:precision,proofs:proofs);
            return Result("eligible_link_proposal",["unique_approved_name_coordinate_match","proposal_only_not_authorized_to_publish"],"attraction",precision,
                [new(matches[0].Id,matches[0].Revision,matches[0].ExistingDraft.Kind)],proofs);
        }
        return Result("eligible_new_proposal",["structured_identity_coordinate_and_type_pass","proposal_only_not_authorized_to_publish"],"attraction",precision,proofs:proofs);
    }
}
