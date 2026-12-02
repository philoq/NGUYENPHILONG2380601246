using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;
namespace TravelPlannerAPI.Controllers;
[ApiController,Authorize,Route("api/knowledge-graph/updates")]
public sealed class KnowledgeUpdatesController(KgSourceUpdates updates,KgDecisionRuns decisions,KgControlledPublication controlled,KgOperations operations,KgRetention retention,KgRetentionExecution erasure):ControllerBase
{
    [HttpPost("retention/erase")]public async Task<IActionResult> EraseRetention([FromBody]KgRetentionEraseRequest request,CancellationToken ct)=>Ok(await erasure.Erase(request,ct));
    [HttpGet("retention/erasures")]public async Task<IActionResult> ErasureHistory([FromQuery]int page=1,CancellationToken ct=default)=>Ok(await erasure.History(page,ct));
    [HttpGet("retention/preview")]public async Task<IActionResult> RetentionPreview([FromQuery]Guid? after=null,[FromQuery]int limit=10,CancellationToken ct=default)=>Ok(await retention.Preview(after,limit,ct));
    [HttpPost("retention/assessments")]public async Task<IActionResult> RecordRetention([FromBody]KgRetentionRequest request,CancellationToken ct)=>Ok(await retention.Record(request,ct));
    [HttpGet("retention/assessments")]public async Task<IActionResult> RetentionHistory([FromQuery]int page=1,CancellationToken ct=default)=>Ok(await retention.History(page,ct));
    [HttpGet("retention/assessments/{id:guid}")]public async Task<IActionResult> RetentionReceipt(Guid id,CancellationToken ct)=>Ok(await retention.Read(id,ct));
    [HttpGet("operations")]public async Task<IActionResult> Operations(CancellationToken ct)=>Ok(await operations.Read(ct));
    [HttpGet("index-preview")]public async Task<IActionResult> IndexPreview(CancellationToken ct)=>Ok(await updates.IndexPreview(ct));
    [HttpPost("index")]public async Task<IActionResult> Index([FromBody]KgIndexRequest request,CancellationToken ct)=>Ok(await updates.BuildIndex(request,ct));
    [HttpGet("preview")]public async Task<IActionResult> Preview([FromQuery]string? after=null,[FromQuery]int limit=20,CancellationToken ct=default)=>Ok(await updates.Preview(after,limit,ct));
    [HttpGet("decision-preview")]public async Task<IActionResult> DecisionPreview([FromQuery]string? after=null,[FromQuery]int limit=20,CancellationToken ct=default)=>Ok(await decisions.Preview(after,limit,ct));
    [HttpGet("publication-preview")]public async Task<IActionResult> PublicationPreview([FromQuery]string? after=null,[FromQuery]int limit=20,CancellationToken ct=default)=>Ok(await controlled.Preview(after,limit,ct));
    [HttpPost("publication-batches")]public async Task<IActionResult> PublishBatch([FromBody]KgControlledRequest request,CancellationToken ct)=>Ok(await controlled.Apply(request,ct));
    [HttpPost("decision-runs")]public async Task<IActionResult> CreateDecision([FromBody]KgDecisionRunRequest request,CancellationToken ct)=>Ok(await decisions.Create(request,ct));
    [HttpGet("decision-runs")]public async Task<IActionResult> Decisions([FromQuery]int page=1,CancellationToken ct=default)=>Ok(await decisions.List(page,ct));
    [HttpGet("decision-runs/{id:guid}")]public async Task<IActionResult> Decision(Guid id,CancellationToken ct)=>Ok(await decisions.Read(id,ct));
    [HttpPost("decision-runs/{id:guid}/retract")]public async Task<IActionResult> Retract(Guid id,[FromBody]KgDecisionRetractRequest request,CancellationToken ct)=>Ok(await decisions.Retract(id,request,ct));
}
