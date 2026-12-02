using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Controllers;

[ApiController,Authorize,Route("api/knowledge-graph/operating")]
public sealed class KnowledgeOperatingController(KgOperatingReview review,KgVisitValidation visits):ControllerBase
{
    [HttpGet("datanla-evidence")]
    public async Task<IActionResult> DatanlaEvidence([FromServices] KgDatanlaEvidence evidence,CancellationToken ct) => Ok(await evidence.Read(ct));
    [HttpPost("datanla-evidence")]
    public async Task<IActionResult> QueueDatanlaEvidence([FromServices] KgDatanlaEvidence evidence,CancellationToken ct)
        => Accepted(new { Status = await evidence.Enqueue(ct) });
    [HttpGet("proposals")]
    public async Task<IActionResult> Queue(CancellationToken ct,[FromQuery] Guid? entityId=null)=>Ok(await review.Queue(entityId,ct));
    [HttpPost("proposals")]
    public async Task<IActionResult> Submit([FromBody] KgOperatingDraft draft,CancellationToken ct)=>Ok(await review.Submit(draft,ct));
    [HttpPost("review")]
    public async Task<IActionResult> Review([FromBody] KgOperatingDecision decision,CancellationToken ct)=>Ok(await review.Review(decision,ct));
    [HttpPost("entities/{entityId:guid}/validate-visit")]
    public async Task<IActionResult> Visit(Guid entityId,[FromBody] KgVisitRequest request,CancellationToken ct)=>Ok(await visits.Inspect(entityId,request,ct));
}
