using System;
using System.Linq;
using System.Threading.Tasks;
using flyservice.Data;
using flyservice.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace flyservice.Controllers
{
    public class AdminUsersController : Controller
    {
        private readonly ApplicationDbContext _context;

        public AdminUsersController(ApplicationDbContext context)
        {
            _context = context;
        }

        private bool IsAdminLogged()
        {
            return HttpContext.Session.GetString("AdminLogged") == "true";
        }

        // GET: /AdminUsers
        public async Task<IActionResult> Index()
        {
            if (!IsAdminLogged())
                return RedirectToAction("Login", "Admin");

            var users = await _context.Users
                .OrderByDescending(u => u.CreatedAt)
                .ToListAsync();

            return View(users);
        }

        // GET: /AdminUsers/Details/5
        public async Task<IActionResult> Details(int id)
        {
            if (!IsAdminLogged())
                return RedirectToAction("Login", "Admin");

            var user = await _context.Users
                .Include(u => u.Bookings)
                    .ThenInclude(b => b.TravelPackage)
                .Include(u => u.Orders)
                    .ThenInclude(o => o.OrderItems)
                        .ThenInclude(oi => oi.TravelPackage)
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user == null) return NotFound();

            return View(user);
        }

        // POST: /AdminUsers/ToggleActive/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleActive(int id)
        {
            if (!IsAdminLogged())
                return RedirectToAction("Login", "Admin");

            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == id);
            if (user == null) return NotFound();

            user.IsActive = !user.IsActive;
            await _context.SaveChangesAsync();

            TempData["Success"] = "User status updated successfully.";
            return RedirectToAction("Index");
        }

        // GET: /AdminUsers/Create
        public IActionResult Create()
        {
            if (!IsAdminLogged())
                return RedirectToAction("Login", "Admin");

            return View();
        }

        // POST: /AdminUsers/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(User model, string confirmPassword)
        {
            if (!IsAdminLogged())
                return RedirectToAction("Login", "Admin");

            // תמיד ברירת מחדל
            model.MaxActiveBookings = 3;

            if (!ModelState.IsValid)
                return View(model);

            if (model.Password != confirmPassword)
            {
                ViewBag.Error = "Passwords do not match.";
                return View(model);
            }

            bool emailExists = await _context.Users
                .AnyAsync(u => u.Email.Trim().ToLower() == model.Email.Trim().ToLower());

            if (emailExists)
            {
                ViewBag.Error = "Email already exists.";
                return View(model);
            }

            model.CreatedAt = DateTime.Now;
            model.IsActive = true;

            _context.Users.Add(model);
            await _context.SaveChangesAsync();

            TempData["Success"] = "New user created successfully.";
            return RedirectToAction("Index");
        }

        // ✅ POST: /AdminUsers/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            if (!IsAdminLogged())
                return RedirectToAction("Login", "Admin");

            // טוענים גם תלויים כדי למחוק בלי שגיאות FK
            var user = await _context.Users
                .Include(u => u.CartItems)
                .Include(u => u.WaitingListEntries)
                .Include(u => u.Bookings)
                .Include(u => u.Orders)
                    .ThenInclude(o => o.OrderItems)
                .FirstOrDefaultAsync(u => u.Id == id);

            if (user == null) return NotFound();

            try
            {
                // Trip Reviews (ביקורות על טיולים)
                var tripReviews = await _context.TripReviews
                    .Where(tr => tr.UserId == id)
                    .ToListAsync();
                if (tripReviews.Any())
                    _context.TripReviews.RemoveRange(tripReviews);

                // Site Feedback (משוב על האתר)
                var siteFeedbacks = await _context.SiteFeedbacks
                    .Where(sf => sf.UserId == id)
                    .ToListAsync();
                if (siteFeedbacks.Any())
                    _context.SiteFeedbacks.RemoveRange(siteFeedbacks);

                // OrderItems -> Orders
                if (user.Orders != null && user.Orders.Any())
                {
                    var allOrderItems = user.Orders
                        .Where(o => o.OrderItems != null)
                        .SelectMany(o => o.OrderItems)
                        .ToList();

                    if (allOrderItems.Any())
                        _context.OrderItems.RemoveRange(allOrderItems);

                    _context.Orders.RemoveRange(user.Orders);
                }

                // Bookings
                if (user.Bookings != null && user.Bookings.Any())
                    _context.Bookings.RemoveRange(user.Bookings);

                // Cart
                if (user.CartItems != null && user.CartItems.Any())
                    _context.CartItems.RemoveRange(user.CartItems);

                // Waiting list
                if (user.WaitingListEntries != null && user.WaitingListEntries.Any())
                    _context.WaitingListEntries.RemoveRange(user.WaitingListEntries);

                // Finally user
                _context.Users.Remove(user);

                await _context.SaveChangesAsync();
                TempData["Success"] = "User deleted successfully.";
            }
            catch (DbUpdateException ex)
            {
                TempData["Error"] = $"Cannot delete this user because related data exists (FK constraint). Error: {ex.Message}";
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"An error occurred while deleting the user: {ex.Message}";
            }

            return RedirectToAction("Index");
        }
    }
}
