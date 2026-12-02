using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Controllers;

[ApiController,Authorize,Route("api/knowledge-graph/access")]
public sealed class KnowledgeAccessController(KgAccessReview review,KgRouting routing,KgAccessPilot pilot,KgAccessSourcePilot sourcePilot):ControllerBase
{
    public sealed record SourceCommit(string PreviewHash);
    [HttpGet("source-pilot")]
    public async Task<IActionResult> SourcePreview(CancellationToken ct)=>Ok(await sourcePilot.Run(false,ct));
    [HttpPost("source-pilot")]
    public async Task<IActionResult> SourceImport([FromBody] SourceCommit request,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(request.PreviewHash)) return BadRequest(new { message="Cần xem trước hồ sơ nguồn." });
        return Ok(await sourcePilot.Run(true,ct,request.PreviewHash));
    }
    [HttpGet("pilot-report")]
    public async Task<IActionResult> Pilot(CancellationToken ct)=>Ok(await pilot.Report(ct));
    [HttpGet("proposals")]
    public async Task<IActionResult> Queue([FromQuery] Guid entityId,CancellationToken ct,[FromQuery] int page=1)=>Ok(await review.Queue(entityId,page,ct));
    [HttpPost("proposals")]
    public async Task<IActionResult> Submit([FromBody] KgAccessDraft draft,CancellationToken ct)=>Ok(await review.Submit(draft,ct));
    [HttpPost("review")]
    public async Task<IActionResult> Review([FromBody] KgAccessDecision decision,CancellationToken ct)=>Ok(await review.Review(decision,ct));
    [HttpGet("candidates")]
    public async Task<IActionResult> Candidates([FromQuery] Guid entityId,[FromQuery] DateTimeOffset at,CancellationToken ct,[FromQuery] string mode="car",[FromQuery] bool origin=false)
        =>Ok(await routing.Candidates(entityId,mode,at,origin,ct));
    [HttpPost("inspect-route")]
    public async Task<IActionResult> Inspect([FromBody] KgRouteRequest request,CancellationToken ct)=>Ok(await routing.Inspect(request,ct));
}
