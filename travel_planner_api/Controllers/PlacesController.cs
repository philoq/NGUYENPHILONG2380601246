using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers;

[ApiController, Authorize, Route("api/places")]
public class PlacesController(GooglePlacesService places) : ControllerBase
{
    [HttpGet("status")]
    public IActionResult Status() => Ok(new { provider = "google", configured = places.Configured });

    [HttpGet("search")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Search([FromQuery] string query, CancellationToken ct, [FromQuery] bool dalatOnly = false)
        => Ok(await places.Search(query, dalatOnly, ct));
}
