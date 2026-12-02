using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers;

[ApiController, Authorize, Route("api/admin/knowledge/opening-hours-discovery")]
public sealed class KnowledgeOpeningHoursDiscoveryController(CatalogAccess access,KgOpeningHoursDiscovery discovery) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        access.RequireEditor();
        return Ok(await discovery.Read(ct));
    }
}
