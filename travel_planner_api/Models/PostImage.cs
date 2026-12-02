using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TravelPlannerAPI.Models;

public class PostImage
{
    [Key]
    public int ImageId { get; set; }

    public int PostId { get; set; }

    [Required]
    [MaxLength(500)]
    public string ImageUrl { get; set; } = null!;

    public DateTime? CreatedAt { get; set; }

    [ForeignKey("PostId")]
    public virtual Post? Post { get; set; }
}
