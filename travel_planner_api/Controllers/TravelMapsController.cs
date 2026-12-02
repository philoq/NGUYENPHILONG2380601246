using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers;

[ApiController, Authorize, Route("api/travel-maps")]
public class TravelMapsController(TravelMapService maps) : ControllerBase
{
    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] string query, CancellationToken ct, [FromQuery] bool dalatOnly = false) => Ok(await maps.Search(query, ct, dalatOnly));
    [HttpGet("hours/{type}/{id:long}")]
    public async Task<IActionResult> Hours(string type, long id, CancellationToken ct) => Ok(await maps.Hours(type, id, ct));
    [HttpPost("route")]
    public async Task<IActionResult> Route([FromBody] MapRouteRequest request, CancellationToken ct) => Ok(await maps.Route(request, ct));
}
