using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace flyservice.Models
{
    public class Notification
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public int UserId { get; set; }

        [ForeignKey("UserId")]
        public User User { get; set; }

        [Required]
        [StringLength(200)]
        public string Title { get; set; } = "";

        [Required]
        [StringLength(1000)]
        public string Message { get; set; } = "";

        public NotificationType Type { get; set; } = NotificationType.Info;

        public bool IsRead { get; set; } = false;

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        public DateTime? ReadAt { get; set; }

        // Optional: Link to related entity
        public int? RelatedEntityId { get; set; }
        public string? RelatedEntityType { get; set; } // "Order", "WaitingList", "Package", etc.
    }

    public enum NotificationType
    {
        Info,
        Success,
        Warning,
        Error,
        WaitingList,
        Order,
        Payment
    }
}
