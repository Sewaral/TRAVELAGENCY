using flyservice.Data;
using flyservice.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace flyservice.Controllers
{
    public class ReviewsController : Controller
    {
        private readonly ApplicationDbContext _context;

        public ReviewsController(ApplicationDbContext context)
        {
            _context = context;
        }

        private int? CurrentUserId() => HttpContext.Session.GetInt32("UserId");

        // --- TRIP REVIEW (רק מי שקנה יכול לכתוב) ---
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddTripReview(int travelPackageId, int rating, string comment)
        {
            var userId = CurrentUserId();
            if (userId == null) return RedirectToAction("Login", "Auth");

            // בדיקה שהמשתמש קנה בפועל (Order Paid + OrderItem של אותה חבילה)
            bool purchased = await _context.Orders
                .Include(o => o.OrderItems)
                .AnyAsync(o => o.UserId == userId && o.IsPaid &&
                               o.OrderItems.Any(oi => oi.TravelPackageId == travelPackageId));

            if (!purchased)
            {
                TempData["Error"] = "You can review only trips you have purchased.";
                return RedirectToAction("Book", "Trips", new { id = travelPackageId });
            }

            // בדיקה האם כבר יש Review (Unique constraint גם יגן)
            bool already = await _context.TripReviews
                .AnyAsync(r => r.UserId == userId && r.TravelPackageId == travelPackageId);

            if (already)
            {
                TempData["Error"] = "You already reviewed this trip.";
                return RedirectToAction("Book", "Trips", new { id = travelPackageId });
            }

            if (rating < 1 || rating > 5 || string.IsNullOrWhiteSpace(comment))
            {
                TempData["Error"] = "Please provide rating (1-5) and a comment.";
                return RedirectToAction("Book", "Trips", new { id = travelPackageId });
            }

            var review = new TripReview
            {
                UserId = userId.Value,
                TravelPackageId = travelPackageId,
                Rating = rating,
                Comment = comment.Trim(),
                CreatedAt = DateTime.Now,
                IsApproved = true // כל הדירוגים מופיעים מיד
            };

            _context.TripReviews.Add(review);
            await _context.SaveChangesAsync();

            TempData["Success"] = "Thank you for your review! It has been published.";
            return RedirectToAction("Book", "Trips", new { id = travelPackageId });
        }

        // --- SITE FEEDBACK (מופיע בעמוד הראשי אחרי אישור אדמין) ---
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddSiteFeedback(int rating, string comment)
        {
            var userId = CurrentUserId(); // יכול להיות null

            if (rating < 1 || rating > 5 || string.IsNullOrWhiteSpace(comment))
            {
                TempData["Error"] = "Please provide rating (1-5) and a comment.";
                return RedirectToAction("Index", "Home");
            }

            var fb = new SiteFeedback
            {
                UserId = userId,
                Rating = rating,
                Comment = comment.Trim(),
                CreatedAt = DateTime.Now,
                IsApproved = true // כל הדירוגים מופיעים מיד
            };

            _context.SiteFeedbacks.Add(fb);
            await _context.SaveChangesAsync();

            TempData["Success"] = "Thank you for your feedback! It has been published.";
            return RedirectToAction("Index", "Home");
        }
    }
}
