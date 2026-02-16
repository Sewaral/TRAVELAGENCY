using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace flyservice.Models
{
    public class SiteFeedback
    {
        public int Id { get; set; }

        // אופציונלי: אם לא מחובר — אפשר להשאיר null
        public int? UserId { get; set; }

        [ForeignKey("UserId")]
        public User? User { get; set; }

        [Range(1, 5)]
        public int Rating { get; set; }

        [Required, StringLength(800)]
        public string Comment { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.Now;

        // רק Approved מוצג בעמוד הראשי
        public bool IsApproved { get; set; } = false;
    }
}
