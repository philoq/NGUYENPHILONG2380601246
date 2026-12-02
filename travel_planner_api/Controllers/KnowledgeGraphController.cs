using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers;

[ApiController, Authorize, Route("api/knowledge-graph")]
public sealed class KnowledgeGraphController(KnowledgeGraphService knowledge, CatalogAccess access, KgOntology ontology) : ControllerBase
{
    [HttpGet("contract")]
    public IActionResult Contract() { access.RequireEditor(); return Ok(ontology.Contract); }
    [HttpGet("operational-contract")]
    public IActionResult OperationalContract() { access.RequireEditor(); return Ok(KgOntology.Operations.Contract); }
    [HttpGet("planner-readiness")]
    public async Task<IActionResult> PlannerReadiness([FromServices] KgPlannerReadiness readiness, DateOnly? date, CancellationToken ct)
    {
        access.RequireEditor();
        var sample = date ?? DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).AddDays(1);
        return Ok(await readiness.Read(sample, ct));
    }
    [HttpGet("entities/{id:guid}/operational-readiness")]
    public async Task<IActionResult> OperationalReadiness(Guid id, [FromServices] KgOperationalEligibility eligibility,
        CancellationToken ct, [FromQuery] DateTimeOffset? at = null, [FromQuery] string purpose = "display")
        => Ok(await eligibility.Inspect(id, at ?? DateTimeOffset.UtcNow, purpose, ct));
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct) => Ok(await knowledge.Status(ct));
    [HttpGet("entities")]
    public async Task<IActionResult> Entities(CancellationToken ct, [FromQuery] string? query = null, [FromQuery] int limit = 30)
        => Ok(await knowledge.Search(query, limit, ct));
    [HttpGet("entities/{id:guid}")]
    public async Task<IActionResult> Entity(Guid id, CancellationToken ct) => Ok(await knowledge.Detail(id, ct));
    [HttpGet("legacy/{table}/{id:int}")]
    public async Task<IActionResult> Legacy(string table, int id, CancellationToken ct) => Ok(await knowledge.LegacyDetail(table, id, ct));
    [HttpPost("bridge")]
    public async Task<IActionResult> Bridge([FromBody] KgImportRequest request, CancellationToken ct) => Ok(await knowledge.Import(request, ct));
}
