using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;
namespace TravelPlannerAPI.Controllers;
[ApiController,Authorize,Route("api/knowledge-graph/quality")]
public sealed class KnowledgeQualityController(KgPlaceQualityService service):ControllerBase
{
    [HttpGet("tasks")]public async Task<IActionResult> Tasks([FromQuery]int page=1,[FromQuery]bool history=false,[FromQuery]int pageSize=20,CancellationToken ct=default)=>Ok(await service.Queue(page,ct,history,pageSize));
    [HttpPost("scan")]public async Task<IActionResult> Scan([FromBody]KgQualityScanRequest request,CancellationToken ct)=>Ok(await service.Scan(request,ct));
    [HttpPost("run")]public async Task<IActionResult> Run([FromBody]KgQualityRunRequest request,CancellationToken ct)=>Ok(await service.Run(request,ct));
}
