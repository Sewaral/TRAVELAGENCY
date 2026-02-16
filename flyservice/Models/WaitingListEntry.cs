using flyservice.Models;
namespace flyservice.Models
{
    public class WaitingListEntry
    {
        public int Id { get; set; }
        public int UserId { get; set; }
        public int TravelPackageId { get; set; }
        public int RequestedRooms { get; set; }
        public int PositionInQueue { get; set; }
        public DateTime JoinedAt { get; set; }
        public bool IsActive { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public bool IsNotified { get; set; } = false;
        public DateTime? NotifiedAt { get; set; }
        public bool RoomReserved { get; set; } = false;
        public DateTime? ReservedAt { get; set; }
        public int? OfferedRooms { get; set; } // How many rooms we offered to user

        // ADD THESE TWO PROPERTIES:
        public bool IsPartialOffer { get; set; } = false; // True if offering less than requested
        public bool OfferAccepted { get; set; } = false; // True if user accepted partial offer

        // Navigation properties
        public User User { get; set; }
        public TravelPackage TravelPackage { get; set; }
    }
}