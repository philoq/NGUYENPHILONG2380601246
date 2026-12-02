using System;
using System.Text.Json.Serialization;

namespace TravelPlannerAPI.Models;

public partial class PropertyImage
{
    public int ImageId { get; set; }

    public int PropertyId { get; set; }

    public string ImageUrl { get; set; } = null!;

    public DateTime? CreatedAt { get; set; }

    [JsonIgnore]
    public virtual Property Property { get; set; } = null!;
}
