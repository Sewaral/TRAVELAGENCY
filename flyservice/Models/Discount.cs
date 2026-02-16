using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace flyservice.Models
{
    public class Discount
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int Id { get; set; }


        [Required]
        public int TravelPackageId { get; set; }

        [Required]
        [Display(Name = "Discounted Price")]
        [Column(TypeName = "decimal(18,2)")]
        public decimal NewPrice { get; set; }

        [Display(Name = "Original Price")]
        [Column(TypeName = "decimal(18,2)")]
        public decimal OriginalPrice { get; set; }
        [Required]
        [Display(Name = "Start Date")]
        public DateTime StartDate { get; set; } = DateTime.Now;

        [Required]
        [Display(Name = "End Date")]
        public DateTime EndDate { get; set; }
        [Display(Name = "Original Extra Room Price")]
        [Column(TypeName = "decimal(18,2)")]
        public decimal OriginalExtraRoomPrice { get; set; }

        [Display(Name = "New Extra Room Price")]
        [Column(TypeName = "decimal(18,2)")]
        public decimal? ExtraRoomNewPrice { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;

        // FIX: Make the navigation property nullable
        [ForeignKey("TravelPackageId")]
        public virtual TravelPackage? TravelPackage { get; set; }  // Added ? to make it nullable
        [NotMapped]
        public bool IsActive => DateTime.Now >= StartDate && DateTime.Now <= EndDate;
    }

}