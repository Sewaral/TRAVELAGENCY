using flyservice.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace flyservice.Controllers
{
    public class HomeController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly ILogger<HomeController> _logger;
        public HomeController(ApplicationDbContext context, ILogger<HomeController> logger)
        {
            _context = context;
            _logger = logger;
        }

      

        public IActionResult Privacy()
        {
            return View();
        }
        public async Task<IActionResult> Index()
        {
            // Get travel packages from database with active discounts
            var packages = await _context.TravelPackages
                .Include(p => p.Discounts)
                .Where(p => p.Price > 0) // Only show packages with price
                .OrderByDescending(p => p.Id) // Show newest first
                .Take(6) // Limit to 6 packages for home page
                .ToListAsync();

            // Calculate active discounts for each package
            foreach (var package in packages)
            {
                var activeDiscount = package.Discounts?
                    .Where(d => d.EndDate >= DateTime.Now)
                    .OrderByDescending(d => d.EndDate)
                    .FirstOrDefault();

                ViewData[$"ActiveDiscount_{package.Id}"] = activeDiscount;
            }

            ViewData["TravelPackages"] = packages;
            ViewData["TotalPackages"] = await _context.TravelPackages.CountAsync();

            var feedbacks = await _context.SiteFeedbacks
    .Include(f => f.User)
    .OrderByDescending(f => f.CreatedAt) // כל הדירוגים, ללא בדיקת IsApproved
    .Take(6)
    .ToListAsync();

            ViewData["ApprovedFeedbacks"] = feedbacks;

            return View();
        }

    }
}