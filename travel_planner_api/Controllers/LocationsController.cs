using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Collections.Generic;
using System.Threading.Tasks;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class LocationsController : ControllerBase
    {
        private readonly ILocationService _locationService;

        public LocationsController(ILocationService locationService)
        {
            _locationService = locationService;
        }

        [HttpGet("search")]
        [AllowAnonymous]
        public async Task<IActionResult> SearchLocations([FromQuery] string query)
        {
            var locations = await _locationService.SearchLocationsAsync(query);
            return Ok(locations);
        }

        [HttpPost("parse-map-url")]
        [AllowAnonymous]
        public async Task<IActionResult> ParseMapUrl([FromBody] ParseMapRequest req)
        {
            var result = await _locationService.ParseMapUrlAsync(req);
            return Ok(result);
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<Location>>> GetLocations()
        {
            var locations = await _locationService.GetLocationsAsync();
            return Ok(locations);
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<Location>> GetLocation(int id)
        {
            var location = await _locationService.GetLocationAsync(id);

            if (location == null)
            {
                return NotFound();
            }

            return location;
        }

        [HttpPut("{id}")]
        public IActionResult PutLocation(int id, [FromBody] CatalogDraft request, [FromServices] CatalogAccess access)
        {
            access.RequireEditor();
            return BadRequest(new { message = "Sửa địa điểm qua /api/location-catalog/entries để lưu lịch sử và duyệt lại." });
        }

        [HttpPost]
        public IActionResult PostLocation([FromBody] CatalogDraft request, [FromServices] CatalogAccess access)
        {
            access.RequireEditor();
            return BadRequest(new { message = "Thêm danh mục qua chức năng nhập xem trước hoặc gửi đề xuất địa điểm." });
        }

        [HttpDelete("{id}")]
        public IActionResult DeleteLocation(int id, [FromServices] CatalogAccess access)
        {
            access.RequireEditor();
            return BadRequest(new { message = "Dùng thao tác lưu trữ danh mục để bảo toàn các chuyến đi đang tham chiếu." });
        }
    }
}
