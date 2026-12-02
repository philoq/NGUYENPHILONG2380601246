using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Controllers;

[ApiController,Authorize,Route("api/knowledge-graph/pricing")]
public sealed class KnowledgePricingController(KgPricingService pricing,KgPricingReview review,KgPricingIntake intake):ControllerBase
{
    public sealed record PilotCommit(string PreviewHash);
    [HttpGet("pilot")]
    public async Task<IActionResult> Pilot(CancellationToken ct)=>Ok(await KgPricingPilot.Run(intake,false,ct));
    [HttpPost("pilot")]
    public async Task<IActionResult> ImportPilot([FromBody] PilotCommit request,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(request.PreviewHash)) return BadRequest(new { message="Cần xem trước lô nhập." });
        return Ok(await KgPricingPilot.Run(intake,true,ct,request.PreviewHash));
    }
    [HttpPost("intake")]
    public async Task<IActionResult> Import([FromBody] KgPricingIntakeRequest request,CancellationToken ct)=>Ok(await intake.Import(request,ct));
    [HttpPost("review-batch")]
    public async Task<IActionResult> ReviewBatch([FromBody] KgPricingBatchRequest request,CancellationToken ct)=>Ok(await intake.ReviewBatch(request,ct));
    [HttpGet("proposals")]
    public async Task<IActionResult> Queue([FromQuery] Guid entityId,CancellationToken ct,[FromQuery] int page=1)=>Ok(await review.Queue(entityId,page,ct));
    [HttpPost("proposals")]
    public async Task<IActionResult> Submit([FromBody] KgPricingDraft draft,CancellationToken ct)=>Ok(await review.Submit(draft,ct));
    [HttpPost("review")]
    public async Task<IActionResult> Review([FromBody] KgPricingDecision decision,CancellationToken ct)=>Ok(await review.Review(decision,ct));
    [HttpPost("calculate-items")]
    public async Task<IActionResult> Calculate([FromBody] KgPriceCalculationRequest request,CancellationToken ct)
        =>Ok(await pricing.Calculate(request,ct));

    [HttpPost("calculate-budget")]
    public async Task<IActionResult> Budget([FromBody] KgBudgetRequest request,CancellationToken ct)
        =>Ok(await pricing.CalculateBudget(request,ct));
}
