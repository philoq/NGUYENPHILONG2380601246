using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models
{
    public class Category
    {
        public int Id { get; set; }
        public string Name { get; set; } = null!;

        [JsonIgnore]
        public ICollection<Location> Locations { get; set; } = new List<Location>();
    }
}