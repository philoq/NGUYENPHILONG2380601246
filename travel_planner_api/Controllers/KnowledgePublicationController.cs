using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.KnowledgeGraph;

namespace TravelPlannerAPI.Controllers;

[ApiController, Authorize, Route("api/knowledge-graph/publication")]
public sealed class KnowledgePublicationController(KgPublicationService service, IKgCatalogSynchronizer synchronizer) : ControllerBase
{
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] List<Guid> ids, CancellationToken ct) => Ok(await service.Preview(ids, ct));
    [HttpPost("publish")]
    public async Task<IActionResult> Publish([FromBody] KgPublishBatch request, CancellationToken ct) => Ok(await service.Publish(request, ct));
    [HttpPost("sync")]
    public async Task<IActionResult> Sync(CancellationToken ct) => Ok(await synchronizer.Sync(ct));
}
