using flyservice.Models;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace flyservice.Models
{
    public class CartItem
    {
        public int Id { get; set; }

        [Required]
        public int UserId { get; set; }

        [Required]
        public int TravelPackageId { get; set; }

        [Required]
        [Range(1, 10, ErrorMessage = "Number of rooms must be between 1 and 10")]
        public int NumberOfRooms { get; set; }

        [Required]
        [Range(0, 5, ErrorMessage = "Extra rooms must be between 0 and 5")]
        public int ExtraRooms { get; set; }

        [Required]
        [Range(1, 30, ErrorMessage = "Number of people must be between 1 and 30")]
        public int NumberOfPeople { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal Price { get; set; }

        [Required]
        [Range(1, 10, ErrorMessage = "Quantity must be between 1 and 10")]
        public int Quantity { get; set; } = 1;

        // WAITING LIST PROPERTIES
        public bool IsWaitingListItem { get; set; } = false;
        public int? WaitingListEntryId { get; set; }
        public int? WaitingListPosition { get; set; }

        // NEW PROPERTIES FOR WAITING LIST
        [Display(Name = "Available for Purchase")]
        public bool AvailableForPurchase { get; set; } = false;

        [Display(Name = "Purchase Deadline")]
        public DateTime? PurchaseDeadline { get; set; }

        // ADD THIS: To track original request for partial offers
        public int? OriginalRequestedRooms { get; set; }
        public int? OfferedRooms { get; set; }
        // Navigation properties
        [ForeignKey("UserId")]
        public virtual User User { get; set; }

        [ForeignKey("TravelPackageId")]
        public virtual TravelPackage TravelPackage { get; set; }

        [ForeignKey("WaitingListEntryId")]
        public virtual WaitingListEntry WaitingListEntry { get; set; }

        // Calculated property
        [NotMapped]
        public decimal TotalPrice => (Price * NumberOfRooms) +
                                     ((TravelPackage?.ExtraRoomPrice ?? 0) * ExtraRooms) * Quantity;
    }
}