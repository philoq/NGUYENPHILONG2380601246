using Microsoft.AspNetCore.Mvc;
using TravelPlannerAPI.Models;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using System;
using TravelPlannerAPI.DTOs;
using TravelPlannerAPI.Services;

namespace TravelPlannerAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PropertiesController : ControllerBase
    {
        private readonly IPropertyService _propertyService;

        public PropertiesController(IPropertyService propertyService)
        {
            _propertyService = propertyService;
        }

        // GET: api/Properties
        [HttpGet]
        public async Task<ActionResult<IEnumerable<Property>>> GetProperties([FromQuery] string? search, [FromQuery] decimal? maxPrice, [FromQuery] int? guests, [FromQuery] int? rooms, [FromQuery] DateTime? checkIn, [FromQuery] DateTime? checkOut)
        {
            var properties = await _propertyService.GetPropertiesAsync(search, maxPrice, guests, rooms, checkIn, checkOut);
            return Ok(properties);
        }

        // GET: api/Properties/5
        [HttpGet("{id}")]
        public async Task<ActionResult<Property>> GetProperty(int id)
        {
            var property = await _propertyService.GetPropertyAsync(id);

            if (property == null)
            {
                return NotFound();
            }

            return property;
        }

        // POST: api/Properties
        [HttpPost]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("uploads")]
        [RequestSizeLimit(35 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 35 * 1024 * 1024)]
        [Authorize]
        public async Task<ActionResult<Property>> CreateProperty([FromForm] CreatePropertyDto dto)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int hostId))
            {
                return Unauthorized();
            }

            var property = await _propertyService.CreatePropertyAsync(dto, hostId);
            return CreatedAtAction(nameof(GetProperty), new { id = property.PropertyId }, property);
        }

        // PUT: api/Properties/5
        [HttpPut("{id}")]
        [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("uploads")]
        [RequestSizeLimit(35 * 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = 35 * 1024 * 1024)]
        [Authorize]
        public async Task<IActionResult> UpdateProperty(int id, [FromForm] UpdatePropertyDto dto)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int hostId))
            {
                return Unauthorized();
            }

            await _propertyService.UpdatePropertyAsync(id, dto, hostId);
            return NoContent();
        }

        // PATCH: api/Properties/5/toggle-status
        [HttpPatch("{id}/toggle-status")]
        [Authorize]
        public async Task<IActionResult> TogglePropertyStatus(int id)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int hostId))
            {
                return Unauthorized();
            }

            var isActive = await _propertyService.TogglePropertyStatusAsync(id, hostId);
            return Ok(new { message = isActive ? "Phòng đang cho thuê" : "Đã ngưng cho thuê", isActive = isActive });
        }

        // GET: api/Properties/Host
        [HttpGet("Host")]
        [Authorize]
        public async Task<ActionResult<IEnumerable<Property>>> GetHostProperties()
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !int.TryParse(userIdStr, out int hostId))
            {
                return Unauthorized();
            }

            var properties = await _propertyService.GetHostPropertiesAsync(hostId);
            return Ok(properties);
        }
    }
}
