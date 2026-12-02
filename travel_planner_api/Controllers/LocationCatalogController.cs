using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers;

[ApiController, Authorize, Route("api/location-catalog")]
public sealed class LocationCatalogController(LocationCatalogService catalog, CatalogAccess access,TravelPlannerAPI.KnowledgeGraph.KgSupplementReview supplement) : ControllerBase
{
    [HttpGet("entries/{id:int}/supplemental-fields")]
    public async Task<IActionResult> SupplementalFields(int id,CancellationToken ct)=>Ok(await supplement.CatalogFields(id,ct));
    [HttpGet("capabilities")]
    public IActionResult Capabilities() => Ok(new { access.IsEditor, access.UserId });
    [HttpGet("seed")]
    public IActionResult Seed()
    {
        access.RequireEditor();
        var stream = typeof(LocationCatalogController).Assembly.GetManifestResourceStream("TravelPlannerAPI.Data.dalat-catalog-seed.json")!;
        return File(stream, "application/json", "dalat-catalog-seed.json");
    }
    [HttpGet("search"), AllowAnonymous]
    public async Task<IActionResult> Search([FromQuery] string query, CancellationToken ct, [FromQuery] string? city = null, [FromQuery] int limit = 10)
        => Ok(await catalog.Search(query, city, limit, ct));
    [HttpGet("search-destinations")]
    public async Task<IActionResult> SearchDestinations(CancellationToken ct) => Ok(await catalog.SearchDestinations(ct));
    [HttpGet("browse-destination")]
    public async Task<IActionResult> BrowseDestination([FromQuery] string city, CancellationToken ct, [FromQuery] int page = 1)
        => Ok(await catalog.BrowseDestination(city, page, ct));
    [HttpGet("discover")]
    public async Task<IActionResult> Discover([FromServices] PlaceDiscovery discovery, [FromQuery] string city,
        [FromQuery] string kind, [FromQuery] string keyword, CancellationToken ct)
    {
        var result = await discovery.Search(city, kind, keyword, ct);
        if (result.SourceError is null) return Ok(result);
        if (result.RetryAfterSeconds is int seconds)
        {
            Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = $"Nguồn tìm kiếm đang bận. Hãy thử lại sau {seconds} giây." });
        }
        return StatusCode(StatusCodes.Status502BadGateway,
            new { message = "Hiện chưa đọc được nguồn tìm kiếm địa điểm." });
    }
    [HttpGet("entries")]
    public async Task<IActionResult> Entries(CancellationToken ct, [FromQuery] string? status = null) => Ok(await catalog.List(status, ct));
    [HttpGet("entries/{id:int}")]
    public async Task<IActionResult> Entry(int id, CancellationToken ct) => Ok(await catalog.GetEntry(id, ct));
    [HttpPost("import")]
    public async Task<IActionResult> Import([FromBody] CatalogImportRequest request, CancellationToken ct) => Ok(await catalog.Import(request, ct));
    [HttpPost("import-csv")]
    public async Task<IActionResult> ImportCsv([FromBody] CatalogCsvRequest request, CancellationToken ct)
    {
        access.RequireEditor();
        return Ok(await catalog.Import(new(CatalogCsvReader.Parse(request.Content), request.Commit), ct));
    }
    [HttpPut("entries/{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] CatalogUpdateRequest request, CancellationToken ct) => Ok(await catalog.Update(id, request, ct));
    [HttpPost("entries/{id:int}/review")]
    public async Task<IActionResult> Review(int id, [FromBody] CatalogReviewRequest request, CancellationToken ct) => Ok(await catalog.Review(id, request, ct));
    [HttpGet("entries/{id:int}/audit")]
    public async Task<IActionResult> Audit(int id, CancellationToken ct) => Ok(await catalog.AuditTrail(id, ct));
    [HttpPost("proposals")]
    public async Task<IActionResult> Propose([FromBody] CatalogProposalRequest request, CancellationToken ct) => Ok(await catalog.Propose(request, ct));
    [HttpGet("proposals")]
    public async Task<IActionResult> Proposals(CancellationToken ct) => Ok(await catalog.Proposals(ct));
    [HttpPost("proposals/{id:int}/reject")]
    public async Task<IActionResult> Reject(int id, [FromBody] CatalogProposalReview request, CancellationToken ct) => Ok(await catalog.RejectProposal(id, request, ct));
}
