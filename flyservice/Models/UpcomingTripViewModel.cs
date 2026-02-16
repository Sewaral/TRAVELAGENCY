using System;

namespace flyservice.Models
{
    public class UpcomingTripViewModel
    {
        public int OrderItemId { get; set; }

        public int PackageId { get; set; }
        public string Destination { get; set; }
        public string Country { get; set; }
        public string Description { get; set; }
        public string ImagePath { get; set; } // Add image path for display

        public DateTime DepartureDate { get; set; }
        public DateTime EndDate { get; set; }

        public DateTime CancellationDeadline { get; set; }
        public bool CanCancel { get; set; }

        public TimeSpan RemainingTime { get; set; }
        public DateTime CancelUntil { get; set; }
        
        public bool IsPast { get; set; }
        public bool IsCancelled { get; set; }
    }
}
