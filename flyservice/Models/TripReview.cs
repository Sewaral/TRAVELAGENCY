using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace flyservice.Models
{
    public class TripReview
    {
        public int Id { get; set; }

        [Required]
        public int TravelPackageId { get; set; }

        [ForeignKey("TravelPackageId")]
        public TravelPackage TravelPackage { get; set; }

        [Required]
        public int UserId { get; set; }

        [ForeignKey("UserId")]
        public User User { get; set; }

        [Range(1, 5)]
        public int Rating { get; set; }

        [Required, StringLength(1000)]
        public string Comment { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        // אדמין מאשר לפני פרסום (כדי לעמוד בדרישה "published")
        public bool IsApproved { get; set; } = false;
    }
}
