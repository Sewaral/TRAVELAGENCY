using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace flyservice.Models
{
    public class User
    {
        public int Id { get; set; }

        [Required]
        [MinLength(4, ErrorMessage = "Username must be at least 4 characters.")]
        public string Username { get; set; } = "";

        [Required]
        [EmailAddress(ErrorMessage = "Invalid email format.")]
        public string Email { get; set; } = "";
        public int MaxActiveBookings { get; set; } = 3; // Default limit

        [Required]
        [MinLength(6, ErrorMessage = "Password must be at least 6 characters.")]
        public string Password { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public bool IsActive { get; set; } = true;

        // Navigation properties - ADD THESE
        public virtual ICollection<WaitingListEntry> WaitingListEntries { get; set; } = new List<WaitingListEntry>();
        public virtual ICollection<CartItem> CartItems { get; set; } = new List<CartItem>();
        public virtual ICollection<Order> Orders { get; set; } = new List<Order>();
        public virtual ICollection<Booking> Bookings { get; set; } = new List<Booking>();
        public bool IsAdmin { get; set; } = false;

    }
}