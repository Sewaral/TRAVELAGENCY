using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace flyservice.Models
{
    public enum PackageType
    {
        Family,
        Honeymoon,
        Adventure,
        Cruise,
        Luxury
    }

    public class TravelPackage
    {
        public int Id { get; set; }

        [Required, StringLength(50)]
        public string Destination { get; set; } = "";

        [Required, StringLength(50)]
        public string Country { get; set; } = "";

        [Required, DataType(DataType.Date)]
        public DateTime StartDate { get; set; } = DateTime.Now.AddDays(7);

        [Required, DataType(DataType.Date)]
        public DateTime EndDate { get; set; } = DateTime.Now.AddDays(14);

        [Required, Range(1, 20000)]
        public decimal Price { get; set; } = 1000;

        [Required, Range(1, 500)]
        public int AvailableRooms { get; set; } = 10;

        [Required]
        public PackageType Type { get; set; }

        [Range(1, 100)]
        public int? AgeLimit { get; set; }

        [StringLength(5000)]
        public string TripDescription { get; set; } = "";
        [Required]
        [DataType(DataType.Date)]
        [Display(Name = "Last Booking Date")]
        public DateTime BookingDeadline { get; set; }
        [Required] [DataType(DataType.Date)]
        [Display(Name = "Last Cancellation Date")]
        public DateTime? CancellationDeadline { get; set; }
        [Required]
        [Display(Name = "Extra Room Price")]
        [Column(TypeName = "decimal(18,2)")]
        public decimal ExtraRoomPrice { get; set; } 

        [Display(Name = "Room Capacity")]
        public int RoomCapacity { get; set; } = 2; // How many people per room

        public string? ImagePath { get; set; }


        public virtual ICollection<Discount>? Discounts { get; set; }
        public virtual ICollection<WaitingListEntry> WaitingList { get; set; } = new List<WaitingListEntry>();

        public bool IsActive { get; set; } = true;
    }
}
