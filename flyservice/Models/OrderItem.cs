using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace flyservice.Models
{
    public class OrderItem
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int OrderId { get; set; }

        [Required]
        public int TravelPackageId { get; set; }

        [Required]
        public int NumberOfRooms { get; set; } = 1;

        public int ExtraRooms { get; set; } = 0;

        public int NumberOfPeople { get; set; } = 1;

        [Column(TypeName = "decimal(18,2)")]
        public decimal Price { get; set; } // מחיר לחדר (כמו בעגלה אצלך)

        [Column(TypeName = "decimal(18,2)")]
        public decimal ExtraRoomPrice { get; set; } = 0;

        // Cancellation
        public bool IsCancelled { get; set; } = false;
        public DateTime? CancelledAt { get; set; }

        // Navigation
        [ForeignKey(nameof(OrderId))]
        public virtual Order Order { get; set; }

        [ForeignKey(nameof(TravelPackageId))]
        public virtual TravelPackage TravelPackage { get; set; }
    }
}
