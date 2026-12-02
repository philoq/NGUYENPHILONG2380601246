using TravelPlannerAPI.Constants;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TravelPlannerAPI.Models;
using TravelPlannerAPI.DTOs;

namespace TravelPlannerAPI.Services
{
    public class LocationService : ILocationService
    {
        private readonly TravelPlannerDbContext _context;
        private readonly LocationCatalogService _catalog;

        public LocationService(TravelPlannerDbContext context, LocationCatalogService catalog)
        {
            _context = context;
            _catalog = catalog;
        }

        public async Task<IEnumerable<object>> SearchLocationsAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return new List<object>();
            }

            return (await _catalog.Search(query, null, 10, default)).Cast<object>().ToList();
        }

        public async Task<object?> ParseMapUrlAsync(ParseMapRequest req)
        {
            if (string.IsNullOrWhiteSpace(req.Url) || !req.Url.Contains("map", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(AppConstants.ErrorMessages.InvalidGoogleMapLink);

            string finalUrl = req.Url;
            
            using var handler = new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false };
            using var client = new System.Net.Http.HttpClient(handler);
            
            if (req.Url.Contains("maps.app.goo.gl") || req.Url.Contains("goo.gl/maps"))
            {
                var response = await client.GetAsync(req.Url);
                if (response.StatusCode == System.Net.HttpStatusCode.Redirect || 
                    response.StatusCode == System.Net.HttpStatusCode.MovedPermanently || 
                    response.StatusCode == System.Net.HttpStatusCode.Found ||
                    response.StatusCode == System.Net.HttpStatusCode.SeeOther)
                {
                    finalUrl = response.Headers.Location?.ToString() ?? finalUrl;
                }
            }
            
            string name = "Địa điểm từ Link Map";
            double? lat = null;
            double? lng = null;
            
            var placeMatch = System.Text.RegularExpressions.Regex.Match(finalUrl, @"/place/([^/]+)/");
            if (placeMatch.Success)
            {
                name = System.Net.WebUtility.UrlDecode(placeMatch.Groups[1].Value.Replace("+", " "));
            }
            
            var coordsMatch = System.Text.RegularExpressions.Regex.Match(finalUrl, @"@(-?\d+\.\d+),(-?\d+\.\d+)");
            if (coordsMatch.Success)
            {
                lat = double.Parse(coordsMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                lng = double.Parse(coordsMatch.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            }

            return new
            {
                name = name,
                address = name,
                latitude = lat,
                longitude = lng,
                originalUrl = finalUrl
            };
        }

        public async Task<IEnumerable<Location>> GetLocationsAsync()
        {
            return await _context.Locations.ToListAsync();
        }

        public async Task<Location?> GetLocationAsync(int id)
        {
            return await _context.Locations.FindAsync(id);
        }

    }
}
