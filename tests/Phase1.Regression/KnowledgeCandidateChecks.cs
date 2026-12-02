using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.Services;

internal static class KnowledgeCandidateChecks
{
    private sealed class Handler:HttpMessageHandler
    {
        public string Reply="{\"scores\":{\"1\":1,\"2\":4}}";public int Calls;public string Body="";
        public HttpStatusCode Status = HttpStatusCode.OK;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;Body=await request.Content!.ReadAsStringAsync(ct);
            var response = request.RequestUri?.Host == "openrouter.ai"
                ? JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = Reply } } } })
                : JsonSerializer.Serialize(new { response = Reply, done_reason = "stop" });
            return new(Status){Content=new StringContent(response,Encoding.UTF8,"application/json")};
        }
    }
    public static async Task Run()
    {
        Check(DalatPlanningIdentity.SameName("Chùa Linh Sơn (Đà Lạt)","Chùa Linh Sơn") && DalatPlanningIdentity.SameName("Chùa Linh Sơn, Đà Lạt","Chùa Linh Sơn"),"terminal Dalat qualifiers match without creating a new source alias");
        Check(!DalatPlanningIdentity.SameName("Dinh I (Đà Lạt)","Dinh II") && !DalatPlanningIdentity.SameName("Chùa Linh Sơn (Huế)","Chùa Linh Sơn") &&
            !DalatPlanningIdentity.SameName("Café A chi nhánh 2 (Đà Lạt)","Café A chi nhánh 1"),"qualifier comparison preserves ordinals, branches and other cities");
        Check(DalatPlanningIdentity.Cluster(11.97226111,108.4419722)=="north" && DalatPlanningIdentity.Cluster(11.93360309,108.41841402)=="west" &&
            DalatPlanningIdentity.Cluster(12.05,108.44)=="outlying","north/west planning clusters preserve outer pilot boundary");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w=>w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var policies=new Dictionary<int,KgSourcePolicy>();var assertions=new Dictionary<int,KgAssertion>();
        void Seed(int id,string name,string visibility="public",bool model=true,bool approved=true,string city="dalat",bool supported=true)
        {
            db.Locations.Add(new(){LocationId=id,Name=name,Address="Public synthetic address",Latitude=11.94,Longitude=108.44,Description="PRIVATE_DESCRIPTION_NEVER_SEND"});
            db.LocationCatalogEntries.Add(new(){Id=id,LocationId=id,City="Đà Lạt",CityKey=city,Kind=id==1?"cafe":"attraction",Status=approved?"approved":"pending",
                IsActive=true,Revision="fixture-"+id,SourceUrl="https://example.org/"+id});
            var root=new KgEntity{TypeCode="Place",ContractVersion="1.0.0",Visibility=visibility,Lifecycle="active"};
            var target=new KgEntity{TypeCode="NameVariant",ContractVersion="1.0.0",Visibility=visibility,Lifecycle="active"};
            var source=new KgSource{SourceKey="test-"+id};var policy=new KgSourcePolicy{SourceId=source.Id,Version="test-v1",Status="approved",
                AllowStoreMetadata=true,AllowDisplay=true,AllowModelInference=model,RecordedAt=DateTime.UtcNow.AddDays(-2)};
            var doc=new KgSourceDocument{SourceId=source.Id,DocumentKey="test-"+id,CanonicalUrl="https://example.org/"+id};
            var run=new KgImportRun{Kind="fixture",Status="completed"};
            var raw=JsonSerializer.Serialize(new {name,note="SECRET_RAW_EDITOR_DRAFT_NEVER_SEND"});
            var version=new KgDocumentVersion{DocumentId=doc.Id,PolicyId=policy.Id,ImportRunId=run.Id,ContentHash=KgOntology.Hash(raw),ContentJson=raw};
            var proof=new KgEvidenceFragment{DocumentVersionId=version.Id,Locator="$.name",ContentHash=KgOntology.Hash(name)};
            var context=KgOntology.Context(("language","und"),("nameKind","primary"));
            var fact=new KgAssertion{SubjectId=root.Id,ObjectId=target.Id,PredicateCode="NAMED_AS",ContractVersion="1.0.0",ReviewState="validated",
                EvidenceStatus=supported?"supported":"insufficient",KnowledgeClass="sourced",OriginKey="fixture-"+id,ContextJson=context,ContextHash=KgOntology.Hash(context)};
            kg.AddRange(root,target,source,policy,doc,run,version,proof,fact,
                new KgPlace{EntityId=root.Id,PlaceKind="attraction"},
                new KgName{EntityId=target.Id,Text=name,NormalizedText=PlaceNameSearch.Key(name)},
                new KgAssertionEvidence{AssertionId=fact.Id,EvidenceId=proof.Id,Relation="supports"},
                new KgLegacyBinding{EntityId=root.Id,LegacyTable="LocationCatalogEntries",LegacyId=id});
            policies[id]=policy;assertions[id]=fact;
        }
        Seed(1,"Café Tùng");Seed(2,"Hồ Tuyền Lâm");Seed(3,"Dinh I");Seed(4,"Dinh II");
        Seed(5,"Private canonical",visibility:"control");Seed(6,"No inference",model:false);Seed(7,"Pending",approved:false);
        Seed(8,"Other city",city:"hanoi");Seed(9,"Insufficient",supported:false);Seed(10,"Expired");policies[10].ExpiresAt=DateTime.UtcNow.AddDays(-1);
        await db.SaveChangesAsync();await kg.SaveChangesAsync();
        var retrieval=new KgPlannerCandidates(db,kg);
        var explainBase=await retrieval.Retrieve(new(){Destination="Đà Lạt",NumberOfDays=1,NumberOfPeople=1});
        var explanationPlan=new AiItineraryResponse{Warnings=["Đã bỏ Hồ Tuyền Lâm vì đầu trên thời gian di chuyển dự trù không vừa khoảng trống."],Days=[new(){DayNumber=1,Destinations=[new(){ActivityType="visit",PlaceId="catalog:1",LocationName="Café Tùng"}]}]};
        var explained=KgPlannerCandidates.Explain(explainBase,explanationPlan,"ollama_bounded_rerank",[2,1]);
        Check(explained.Candidates.Single(c=>c.CatalogId==1) is {Decision:"scheduled",ModelRank:2} &&
            explained.Candidates.Single(c=>c.CatalogId==2) is {Decision:"dropped_timing",ModelRank:1},"model rank is separate from actual scheduling and recorded timing rejection");
        Check(explained.Candidates.Single(c=>c.CatalogId==3).Decision=="not_selected","unspecified rejection does not invent a budget or routing reason");
        var rechecked=KgPlannerCandidates.Explain(explainBase,explanationPlan,"server_revalidated",[2,1]);
        Check(rechecked.Candidates.All(c=>c.ModelRank==null) && rechecked.Candidates.Single(c=>c.CatalogId==2).Decision=="not_selected",
            "save revalidation never trusts client warning text or claims a fresh model ranking");
        var input=new AiItineraryRequest{Destination="Đà Lạt",ProvinceCode="lam-dong",NumberOfDays=1,NumberOfPeople=2,StartDate=new(2026,12,1),Preferences="Dinh 1, văn hóa",ArrivalTime="06:00",DepartureTime="21:00"};
        var result=await retrieval.Retrieve(input);
        Check(result.Candidates.Any(c=>c.CatalogId==3)&&result.Candidates.All(c=>c.CatalogId!=4),"Dinh 1 retrieval retains Dinh I and excludes Dinh II");
        Check(result.Candidates.All(c=>c.CatalogId!=7&&c.CatalogId!=8),"pending and cross-city entries never enter the candidate pool");
        Check(result.Candidates.Where(c=>new[]{5,6,9,10}.Contains(c.CatalogId)).All(c=>!c.ModelEligible),"control, forbidden, unsupported and expired source names cannot be sent to the model");
        Check(result.Candidates.Single(c=>c.CatalogId==5).Evidence.Length==0,"control graph evidence is not returned to the ordinary planner");
        Check(result.Candidates.Single(c=>c.CatalogId==3).Evidence.Any(e=>e.AssertionId==assertions[3].Id && e.ContentHash.Length==64),"canonical traversal retains assertion/evidence/document hashes and policy provenance");
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"AI:Provider","Ollama"},{"Ollama:BaseUrl","http://synthetic.invalid"}}).Build();
        var handler=new Handler();using var client=new HttpClient(handler);var gemini=new GeminiService(client,config);
        var modelSet=result.Candidates.Where(c=>c.CatalogId is 1 or 2).ToArray();
        var order=await gemini.RankKnowledgeCandidatesAsync("thiên nhiên",modelSet);
        Check(order?.SequenceEqual(new[]{2,1})==true,"the API ranks eligible canonical IDs from model scores");
        using var sent=JsonDocument.Parse(handler.Body);var sentPrompt=sent.RootElement.GetProperty("prompt").GetString()!;
        Check(gemini.LastRankingTrace is {Version:"kg5-score-prompt-v2",Outcome:"accepted",PromptHash:{Length:64},SchemaHash:{Length:64}} &&
            gemini.LastRankingTrace.PromptHash==PlanSnapshotService.Hash(sentPrompt) && gemini.LastRankingTrace.ReturnedIds!.SequenceEqual(new[]{2,1}),
            "snapshot model trace records exact prompt digest and validated returned order without raw prompt content");
        Check(!sentPrompt.Contains("SECRET_RAW")&&!sentPrompt.Contains("PRIVATE_DESCRIPTION")&&!sentPrompt.Contains("Private canonical") &&
            !sentPrompt.Contains("CanonicalUrl")&&!sentPrompt.Contains("latitude"),"prompt contains bounded allowed names and preferences, not raw documents, private data or coordinates");
        var scoreSchema=sent.RootElement.GetProperty("format").GetProperty("properties").GetProperty("scores");
        Check(scoreSchema.GetProperty("required").EnumerateArray().Select(x=>x.GetString()).ToHashSet().SetEquals(["1","2"]) &&
            !scoreSchema.GetProperty("additionalProperties").GetBoolean(), "schema constrains the model to one score for each allowed ID");
        handler.Reply="{\"scores\":{\"2\":3,\"1\":3}}";
        Check((await gemini.RankKnowledgeCandidatesAsync(null,modelSet))?.SequenceEqual(modelSet.Select(c=>c.CatalogId))==true,
            "equal scores keep rule order regardless of the order of JSON keys");
        handler.Reply="{\"scores\":{\"2\":4,\"999\":2}}";Check(await gemini.RankKnowledgeCandidatesAsync(null,modelSet)==null &&
            gemini.LastRankingTrace is {Outcome:"rejected",FailureCode:"unknown_catalog_id",ReturnedIds:null},"invented model ID falls back with a diagnostic and no untrusted order");
        handler.Reply="{\"scores\":{\"1\":1,\"1\":4,\"2\":2}}";Check(await gemini.RankKnowledgeCandidatesAsync(null,modelSet)==null &&
            gemini.LastRankingTrace?.FailureCode=="duplicate_catalog_id","duplicate model IDs are rejected with a diagnostic");
        handler.Reply="{\"scores\":{\"1\":1}}";Check(await gemini.RankKnowledgeCandidatesAsync(null,modelSet)==null &&
            gemini.LastRankingTrace?.FailureCode=="incomplete_score_map","a partial score map is rejected with a distinct diagnostic");
        foreach (var invalidScore in new[] { "5", "-1", "2.5", "\"3\"", "null" })
        {
            handler.Reply="{\"scores\":{\"1\":"+invalidScore+",\"2\":2}}";
            Check(await gemini.RankKnowledgeCandidatesAsync(null,modelSet)==null &&
                gemini.LastRankingTrace?.FailureCode=="invalid_catalog_score","invalid score is rejected with a diagnostic");
        }
        handler.Reply="{\"scores\":{\"1\":1,\"2\":2},\"extra\":true}";
        Check(await gemini.RankKnowledgeCandidatesAsync(null,modelSet)==null &&
            gemini.LastRankingTrace?.FailureCode=="unexpected_rank_field","unrequested top-level fields are rejected");
        var before=handler.Calls;await gemini.RankKnowledgeCandidatesAsync(null,result.Candidates.Where(c=>!c.ModelEligible).ToArray());
        Check(handler.Calls==before,"no model call when source inference permission is absent");
        var routerConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AI:RankingProvider"] = "OpenRouter",
            ["OpenRouter:ApiKey"] = "test-only"
        }).Build();
        var routerHandler = new Handler();
        using var routerHttp = new HttpClient(routerHandler);
        var router = new GeminiService(routerHttp, routerConfig);
        Check((await router.RankKnowledgeCandidatesAsync(null, modelSet))?.SequenceEqual(new[]{2,1}) == true &&
            router.LastRankingTrace is { Provider: "OpenRouter", Outcome: "accepted" } && routerHandler.Calls == 1,
            "OpenRouter ranks the existing catalog IDs with a single call");
        routerHandler.Status = HttpStatusCode.TooManyRequests;
        Check(await router.RankKnowledgeCandidatesAsync(null, modelSet) == null && routerHandler.Calls == 2 &&
            router.LastRankingTrace?.FailureCode == "provider_http_429", "OpenRouter rate limits fall back without a retry");
        routerHandler.Status = HttpStatusCode.OK;
        routerHandler.Reply = "{\"scores\":{\"1\":4,\"999\":2}}";
        Check(await router.RankKnowledgeCandidatesAsync(null, modelSet) == null && routerHandler.Calls == 3 &&
            router.LastRankingTrace?.FailureCode == "unknown_catalog_id", "OpenRouter cannot inject catalog IDs");
        var ollamaRankingConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AI:RankingProvider"] = "Ollama",
            ["Ollama:BaseUrl"] = "http://synthetic.invalid"
        }).Build();
        using var rankingHttp = new HttpClient(new Handler());
        var ollamaRankingOnly = new GeminiService(rankingHttp, ollamaRankingConfig);
        Check(!ollamaRankingOnly.UsesOllama &&
            (await ollamaRankingOnly.RankKnowledgeCandidatesAsync(null, modelSet))?.SequenceEqual(new[]{2,1}) == true &&
            ollamaRankingOnly.LastRankingTrace is { Provider: "Ollama", Outcome: "accepted" },
            "Ollama can rank catalog candidates independently of the itinerary generation provider");
        kg.Policies.Add(new(){SourceId=policies[1].SourceId,Version="withdrawn-v2",RecordedAt=DateTime.UtcNow,Status="approved",AllowStoreMetadata=true,AllowDisplay=true,AllowModelInference=false});
        await kg.SaveChangesAsync();Check(!(await retrieval.Retrieve(input)).Candidates.Single(c=>c.CatalogId==1).ModelEligible,"newer source policy cannot be bypassed by an older document policy");
        input.Preferences="thiên nhiên";handler.Reply="{\"scores\":{\"2\":4,\"3\":2,\"4\":2}}";
        db.Users.Add(new(){UserId=1,Username="kg5-fixture",Email="fixture@example.org",PasswordHash="unused"});await db.SaveChangesAsync();
        var service=new AiItineraryService(db,gemini,candidates:retrieval);var plan=(await service.GenerateItineraryAsync(input))!;
        Check(plan.KnowledgeSelection?.CandidateCount>0 && plan.Estimation!=null,"candidate retrieval is integrated before deterministic schedule and estimate verification");
        plan.KnowledgeSelection=plan.KnowledgeSelection! with {CandidateHash="FORGED",Notes=["FORGED_PRIVATE"]};
        await service.SaveGeneratedItineraryAsync(new(){GeneratedData=plan,StartDate=new(2026,12,1)},1);
        var stored=await db.Itineraries.SingleAsync();var context=PlannerPlaceBinding.ReadContext(stored.AiPlanningInputJson)!;
        Check(context.KnowledgeSelection?.SelectionMethod=="server_revalidated" && context.KnowledgeSelection.CandidateHash!="FORGED" &&
            !context.KnowledgeSelection.Notes.Contains("FORGED_PRIVATE"),"save re-retrieves public evidence and never trusts client explanations or provenance");
        var fixture=JsonSerializer.Serialize(new{preview=plan.KnowledgeSelection,saved=context.KnowledgeSelection},new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true});
        Directory.CreateDirectory("docs/evidence/kg5-candidates-20261110");await File.WriteAllTextAsync("docs/evidence/kg5-candidates-20261110/selection.json",fixture);
        Console.WriteLine("PASS: KG-5 candidate traversal, source policy gates, ordinal identity, bounded Ollama, fallback and save provenance.");
    }
    public static async Task LiveReadOnly(bool rank=false,bool trip51=false)
    {
        var config=new ConfigurationBuilder().SetBasePath(Path.GetFullPath("travel_planner_api")).AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json",true).AddEnvironmentVariables().Build();
        var connection=config.GetConnectionString("DefaultConnection");
        await using var db=new TravelPlannerDbContext(new DbContextOptionsBuilder<TravelPlannerDbContext>().UseSqlServer(connection).Options);
        await using var kg=new KnowledgeGraphDbContext(new DbContextOptionsBuilder<KnowledgeGraphDbContext>().UseSqlServer(connection).Options);
        if(db.Database.GetDbConnection().Database!="TravelPlannerDB")throw new InvalidOperationException("Unexpected database for read-only diagnostics.");
        var result=await new KgPlannerCandidates(db,kg).Retrieve(new(){Destination="Đà Lạt",NumberOfDays=3,NumberOfPeople=2,Preferences="thiên nhiên",StayArea="center"});
        if(trip51)
        {
            var report=new{result.Status,result.Version,result.CandidateCount,ModelEligible=result.Candidates.Count(c=>c.ModelEligible),
                OperationCautions=result.Candidates.Where(c=>c.OperationRisk).Select(c=>new{c.CatalogId,c.Name,c.ModelEligible,c.Reasons}),
                DataScope="Read-only public candidate diagnostics; no SQL writes and no model call.",CheckedAt=DateTimeOffset.UtcNow};
            Directory.CreateDirectory("docs/evidence/trip51-quality-fix-20261110");
            await File.WriteAllTextAsync("docs/evidence/trip51-quality-fix-20261110/live-readonly.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine(JsonSerializer.Serialize(report));return;
        }
        if(rank)
        {
            using var client=new HttpClient{Timeout=Timeout.InfiniteTimeSpan};var model=new GeminiService(client,config);
            var order=await model.RankKnowledgeCandidatesAsync("thiên nhiên",result.Candidates);
            var report=new{UsesOllama=model.UsesOllama,Eligible=result.Candidates.Count(c=>c.ModelEligible),Succeeded=order!=null,
                OrderedCatalogIds=order,DataScope="Only eligible public names and synthetic preference; no SQL writes.",CheckedAt=DateTimeOffset.UtcNow};
            Directory.CreateDirectory("docs/evidence/kg52-identity-20261110");
            await File.WriteAllTextAsync("docs/evidence/kg52-identity-20261110/live-ollama-rank.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
            Console.WriteLine(JsonSerializer.Serialize(report));return;
        }
        var summary=new{result.Status,result.CandidateCount,Canonical=result.Candidates.Count(c=>c.EntityId.HasValue),
            WithEvidence=result.Candidates.Count(c=>c.Evidence.Length>0),ModelEligible=result.Candidates.Count(c=>c.ModelEligible),
            IdentityRisks=result.Candidates.Count(c=>c.IdentityRisk),MissingCoordinates=result.Candidates.Count(c=>!c.HasCoordinates),result.Notes};
        Directory.CreateDirectory("docs/evidence/kg5-candidates-20261110");
        await File.WriteAllTextAsync("docs/evidence/kg5-candidates-20261110/live-readonly.json",JsonSerializer.Serialize(summary,new JsonSerializerOptions{WriteIndented=true}));
        Console.WriteLine(JsonSerializer.Serialize(summary));
    }
    private static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS: "+text);}
}
