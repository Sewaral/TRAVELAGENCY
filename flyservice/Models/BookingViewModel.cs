using System;
using System.ComponentModel.DataAnnotations;

namespace flyservice.Models
{
    public class BookingViewModel
    {
        // Package Info
        public int PackageId { get; set; }
        public string Destination { get; set; }
        public decimal BasePrice { get; set; }
        public decimal DiscountedPrice { get; set; }
        public decimal ExtraRoomPrice { get; set; }
        public int AvailableRooms { get; set; }
        public bool HasActiveDiscount { get; set; }
        public DateTime? DiscountEndDate { get; set; }

        // User Input
        [Range(1, 20, ErrorMessage = "Number of people must be between 1 and 20")]
        public int NumberOfPeople { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "At least 1 room is required")]
        public int NumberOfRooms { get; set; }

        [Range(0, 5, ErrorMessage = "Extra rooms must be between 0 and 5")]
        public int ExtraRooms { get; set; }

        // Calculated Properties
        public decimal TotalPrice
        {
            get
            {
                var roomPrice = HasActiveDiscount ? DiscountedPrice : BasePrice;
                return (NumberOfRooms * roomPrice) + (ExtraRooms * ExtraRoomPrice);
            }
        }

        // Add this property (remove setter to make it read-only)
        public bool CanBook { get; set; } // Keep setter for binding from controller
    }
}