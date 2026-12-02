using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.Services;
namespace TravelPlannerAPI.Controllers;
[ApiController,Authorize,Route("api/itineraries/{tripId:int}/plan-snapshots")]
public sealed class PlanSnapshotsController(PlanSnapshotService service):ControllerBase
{
    [HttpGet("replan-input")]
    public async Task<IActionResult> ReplanInput(int tripId)
    {
        if(!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id))return Unauthorized();
        return Ok(await service.ReplanInput(tripId,id));
    }
    [HttpGet]
    public async Task<IActionResult> Read(int tripId)
    {
        if(!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var id))return Unauthorized();
        return Ok(await service.Read(tripId,id));
    }
}
