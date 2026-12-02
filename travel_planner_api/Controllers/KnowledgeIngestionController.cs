using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Controllers;

[ApiController, Authorize, Route("api/knowledge-graph/ingestion")]
public sealed class KnowledgeIngestionController(KgIngestionService ingestion) : ControllerBase
{
    [HttpGet("source")]
    public IActionResult Source() => Ok(ingestion.SourceInfo());
    [HttpPost("jobs")]
    public async Task<IActionResult> Start([FromBody] KgCollectRequest request, CancellationToken ct) => Ok(await ingestion.Submit(request, ct));
    [HttpGet("jobs")]
    public async Task<IActionResult> Jobs(CancellationToken ct) => Ok(await ingestion.Jobs(ct));
    [HttpGet("jobs/{id:guid}")]
    public async Task<IActionResult> Job(Guid id, CancellationToken ct) => Ok(await ingestion.JobDetail(id, ct));
    [HttpPost("jobs/{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Ok(await ingestion.Cancel(id, ct));
    [HttpPost("reprocess")]
    public async Task<IActionResult> Reprocess(CancellationToken ct) => Ok(await ingestion.Reprocess(ct));
    [HttpGet("staging")]
    public async Task<IActionResult> Staging(CancellationToken ct, [FromQuery] int page = 1, [FromQuery] string? status = null, [FromQuery] bool includeHistory = false, [FromQuery] string? query = null) => Ok(await ingestion.Staging(page, status, ct, includeHistory, query));
    [HttpGet("staging/{id:guid}")]
    public async Task<IActionResult> Detail(Guid id, CancellationToken ct) => Ok(await ingestion.StagedDetail(id, ct));
}
