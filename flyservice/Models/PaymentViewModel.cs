using System.ComponentModel.DataAnnotations;

namespace flyservice.Models  // Note: This is in Models namespace, not ViewModels
{
    public class PaymentViewModel
    {
        [Required]
        public int OrderId { get; set; }

        [Required(ErrorMessage = "Please select a payment method")]
        public string PaymentMethod { get; set; } = "Card";

        // Card fields - for validation only, never stored
        [CreditCard(ErrorMessage = "Invalid card number")]
        [Display(Name = "Card Number")]
        public string? CardNumber { get; set; }

        [RegularExpression(@"^(0[1-9]|1[0-2])\/?([0-9]{2})$", ErrorMessage = "Invalid expiry date (MM/YY)")]
        public string? Expiry { get; set; }

        [RegularExpression(@"^[0-9]{3,4}$", ErrorMessage = "Invalid CVV")]
        public string? CVV { get; set; }

        // PayPal fields - for validation only, never stored
        [EmailAddress(ErrorMessage = "Invalid email address")]
        [Display(Name = "PayPal Email")]
        public string? PayPalEmail { get; set; }

        // This is read from the order, not stored
        public decimal TotalAmount { get; set; }
    }
}