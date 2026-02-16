using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace flyservice.Models
{
    public class Booking
    {
        public int Id { get; set; }

        [Required]
        public int UserId { get; set; }

        [ForeignKey("UserId")]
        public User User { get; set; }

        [Required]
        public int TravelPackageId { get; set; }

        [ForeignKey("TravelPackageId")]
        public TravelPackage TravelPackage { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal PricePaid { get; set; }

        public DateTime BookingDate { get; set; } = DateTime.Now;

        [Required]
        [MaxLength(50)]
        public string Status { get; set; } = "Confirmed";

        [Display(Name = "Number of Rooms")]
        public int NumberOfRooms { get; set; } = 1;

        [Display(Name = "Extra Rooms")]
        public int ExtraRooms { get; set; } = 0;

        [Display(Name = "Number of People")]
        public int NumberOfPeople { get; set; } = 1;

        [MaxLength(255)]
        public string Notes { get; set; }
    }
}