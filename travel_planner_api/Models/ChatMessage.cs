using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TravelPlannerAPI.Models
{
    public class ChatMessage
    {
        [Key]
        public int Id { get; set; }
        public int ItineraryId { get; set; }
        public int? UserId { get; set; }

        [Required]
        public string Message { get; set; } = null!;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [ForeignKey("UserId")]
        public virtual User? User { get; set; }
    }
}