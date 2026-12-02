using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;
namespace TravelPlannerAPI.Controllers;
[ApiController,Authorize,Route("api/knowledge-graph/quality/auto-fill")]
public sealed class KnowledgeAutoFillController(KgQualityAutoFill service):ControllerBase
{
    [HttpGet("history")]public async Task<IActionResult> History([FromQuery]int page=1,CancellationToken ct=default)=>Ok(await service.History(page,ct));
    [HttpGet("preview")]public async Task<IActionResult> Preview(CancellationToken ct)=>Ok(await service.Preview(ct));
    [HttpPost("apply")]public async Task<IActionResult> Apply([FromBody]KgAutoFillRequest request,CancellationToken ct)=>Ok(await service.Apply(request,ct));
}
