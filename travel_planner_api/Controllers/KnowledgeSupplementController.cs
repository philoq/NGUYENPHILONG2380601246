using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;
namespace TravelPlannerAPI.Controllers;
[ApiController,Authorize,Route("api/knowledge-graph/supplemental/osm")]
public sealed class KnowledgeSupplementController(KgOsmSupplement service,KgSupplementStaging staging,KgSupplementReview review):ControllerBase
{
    [HttpGet("proposals/{id:guid}/review-preview")]public async Task<IActionResult> ReviewPreview(Guid id,CancellationToken ct)=>Ok(await review.Preview(id,ct));
    [HttpGet("proposals/{id:guid}/field-decisions")]public async Task<IActionResult> ReviewHistory(Guid id,[FromQuery]int page=1,CancellationToken ct=default)=>Ok(await review.History(id,page,ct));
    [HttpPost("field-decisions")]public async Task<IActionResult> Decide([FromBody]KgSupplementReviewRequest request,CancellationToken ct)=>Ok(await review.Decide(request,ct));
    [HttpGet("field-decisions/{id:guid}")]public async Task<IActionResult> DecisionReceipt(Guid id,CancellationToken ct)=>Ok(await review.Receipt(id,ct));
    [HttpGet("catalog/{id:int}/fields")]public async Task<IActionResult> CatalogFields(int id,CancellationToken ct)=>Ok(await review.CatalogFields(id,ct));
    [HttpGet("staging/source")]public async Task<IActionResult> StagingSource(CancellationToken ct)=>Ok(await staging.Source(ct));
    [HttpPost("staging")]public async Task<IActionResult> Stage([FromBody]KgSupplementStageRequest request,CancellationToken ct)=>Ok(await staging.Stage(request,ct));
    [HttpGet("staging")]public async Task<IActionResult> Staging([FromQuery]int page=1,CancellationToken ct=default)=>Ok(await staging.Queue(page,ct));
    [HttpGet("staging/{id:guid}")]public async Task<IActionResult> StagingDetail(Guid id,CancellationToken ct)=>Ok(await staging.Read(id,ct));
    [HttpGet("source")]public IActionResult Source([FromQuery]string provider="overpass")=>Ok(service.Source(provider));
    [HttpGet("targets")]public async Task<IActionResult> Targets([FromQuery]int after=0,CancellationToken ct=default)=>Ok(await service.Targets(after,ct));
    public sealed record PreviewRequest(int CatalogId,string Provider="overpass");
    [HttpPost("preview")]public async Task<IActionResult> Preview([FromBody]PreviewRequest request,CancellationToken ct)=>Ok(await service.Preview(request.CatalogId,ct,request.Provider));
}
