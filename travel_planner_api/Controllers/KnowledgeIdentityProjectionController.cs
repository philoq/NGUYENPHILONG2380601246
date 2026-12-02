using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Controllers;

[ApiController,Authorize,Route("api/knowledge-graph/identity-projection")]
public sealed class KnowledgeIdentityProjectionController(KgIdentityProjection service):ControllerBase
{
    [HttpGet("preview")]
    public async Task<IActionResult> Preview(CancellationToken ct)=>Ok(await service.Preview(ct));
    [HttpPost("apply")]
    public async Task<IActionResult> Apply([FromBody] List<KgIdentityProjectionChoice> choices,CancellationToken ct)=>Ok(await service.Apply(choices,ct));
}
