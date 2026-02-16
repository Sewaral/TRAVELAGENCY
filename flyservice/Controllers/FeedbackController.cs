using System;
using System.Threading.Tasks;
using flyservice.Data;
using flyservice.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace flyservice.Controllers
{
    public class FeedbackController : Controller
    {
        private readonly ApplicationDbContext _context;

        public FeedbackController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: /Feedback
        [HttpGet]
        public IActionResult Index()
        {
            if (HttpContext.Session.GetInt32("UserId") == null)
                return RedirectToAction("Login", "Auth");

            return View();
        }

        // POST: /Feedback/Submit
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(int rating, string comment)
        {
            int? userId = HttpContext.Session.GetInt32("UserId"); // יכול להיות null אם מאפשרים אורח

            if (rating < 1 || rating > 5 || string.IsNullOrWhiteSpace(comment))
            {
                TempData["Error"] = "Please provide rating (1-5) and a comment.";
                return RedirectToAction(nameof(Index));
            }

            _context.SiteFeedbacks.Add(new SiteFeedback
            {
                UserId = userId,
                Rating = rating,
                Comment = comment.Trim(),
                CreatedAt = DateTime.Now,
                IsApproved = false
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = "Thanks! Your feedback will appear after admin approval.";
            return RedirectToAction("Shop", "Trips");
        }
    }
}
