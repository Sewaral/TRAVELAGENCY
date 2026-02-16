using flyservice.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;

namespace flyservice.Controllers
{
    public class AdminReviewsController : Controller
    {
        private readonly ApplicationDbContext _context;

        public AdminReviewsController(ApplicationDbContext context)
        {
            _context = context;
        }

        private bool IsAdminLogged() => HttpContext.Session.GetString("AdminLogged") == "true";

        public async Task<IActionResult> Index()
        {
            if (!IsAdminLogged()) return RedirectToAction("Login", "Admin");

            ViewData["TripReviews"] = await _context.TripReviews
                .Include(r => r.User)
                .Include(r => r.TravelPackage)
                .OrderBy(r => r.IsApproved)
                .ThenByDescending(r => r.CreatedAt)
                .ToListAsync();

            ViewData["SiteFeedbacks"] = await _context.SiteFeedbacks
                .Include(f => f.User)
                .OrderBy(f => f.IsApproved)
                .ThenByDescending(f => f.CreatedAt)
                .ToListAsync();

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteTripReview(int id)
        {
            if (!IsAdminLogged()) return RedirectToAction("Login", "Admin");

            var r = await _context.TripReviews.FindAsync(id);
            if (r != null)
            {
                _context.TripReviews.Remove(r);
                await _context.SaveChangesAsync();
            }
            return RedirectToAction("Index");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteSiteFeedback(int id)
        {
            if (!IsAdminLogged()) return RedirectToAction("Login", "Admin");

            var f = await _context.SiteFeedbacks.FindAsync(id);
            if (f != null)
            {
                _context.SiteFeedbacks.Remove(f);
                await _context.SaveChangesAsync();
            }
            return RedirectToAction("Index");
        }
    }
}
