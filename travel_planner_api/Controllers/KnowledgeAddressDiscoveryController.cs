using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;
namespace TravelPlannerAPI.Controllers;
[ApiController,Authorize,Route("api/knowledge-graph/quality/address-discovery")]
public sealed class KnowledgeAddressDiscoveryController(KgAddressDiscovery service,KgAddressSchedule schedule,TravelPlannerAPI.Services.CatalogAccess access):ControllerBase
{
    [HttpGet("schedule")]public async Task<IActionResult> Schedule(CancellationToken ct){access.RequireEditor();return Ok(await schedule.Status(ct));}
    [HttpGet("sources")]public async Task<IActionResult> Sources(CancellationToken ct)=>Ok(await service.Sources(ct));
    [HttpGet("queue")]public async Task<IActionResult> Queue(CancellationToken ct)=>Ok(await service.Queue(ct));
    [HttpGet("proposal-preview")]public async Task<IActionResult> ProposalPreview(CancellationToken ct)=>Ok(await service.ProposalPreview(ct));
    [HttpGet("proposal-form/{runId:guid}")]public async Task<IActionResult> ProposalForm(Guid runId,CancellationToken ct)=>Ok(await service.ProposalForm(runId,ct));
    [HttpPost("run")]public async Task<IActionResult> Run([FromBody]KgAddressDiscoveryRequest request,CancellationToken ct)=>Ok(await service.Run(request,ct));
    [HttpGet("history")]public async Task<IActionResult> History([FromQuery]int page=1,[FromQuery]bool history=false,CancellationToken ct=default)=>Ok(await service.History(page,ct,history));
}
