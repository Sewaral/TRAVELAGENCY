using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using flyservice.Models;
using flyservice.Data;
using Microsoft.EntityFrameworkCore;

namespace flyservice.Controllers
{
    public class AdminController : Controller
    {
        private readonly ApplicationDbContext _context;

        public AdminController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: /Admin/Login
        public IActionResult Login()
        {
            return View();
        }

        // POST: /Admin/Login
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Login(LoginViewModel model)
        {
            if (ModelState.IsValid)
            {
                // Hardcoded admin credentials (change these in production!)
                if (model.Username == "sadmin" && model.Password == "1234")
                {
                    HttpContext.Session.SetString("AdminLogged", "true");
                    return RedirectToAction("Dashboard", "Admin");
                }

                ViewBag.Error = "Invalid username or password!";
            }

            return View(model);
        }

        // GET: /Admin/Dashboard
        public IActionResult Dashboard()
        {
            var adminLogged = HttpContext.Session.GetString("AdminLogged");
            if (string.IsNullOrEmpty(adminLogged))
                return RedirectToAction("Login");

            return View();
        }

        // GET: /Admin/Orders
        public async Task<IActionResult> Orders(string filter = "all")
        {
            var adminLogged = HttpContext.Session.GetString("AdminLogged");
            if (string.IsNullOrEmpty(adminLogged))
                return RedirectToAction("Login");

            var now = DateTime.Now;

            var orders = await _context.Orders
                .Include(o => o.User)
                .Include(o => o.OrderItems)
                .ThenInclude(oi => oi.TravelPackage)
                .Where(o => o.IsPaid)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();

            // Apply filter
            IEnumerable<Order> filteredOrders = filter switch
            {
                "active" => orders.Where(o => o.OrderItems.Any(oi => 
                    oi.TravelPackage != null && 
                    !oi.IsCancelled && 
                    oi.TravelPackage.EndDate > now)),
                "cancelled" => orders.Where(o => o.OrderItems.Any(oi => oi.IsCancelled)),
                "completed" => orders.Where(o => o.OrderItems.All(oi => 
                    oi.TravelPackage != null && 
                    oi.TravelPackage.EndDate <= now)),
                _ => orders
            };

            ViewBag.Filter = filter;
            ViewBag.TotalOrders = orders.Count;
            ViewBag.ActiveOrders = orders.Count(o => o.OrderItems.Any(oi => 
                oi.TravelPackage != null && 
                !oi.IsCancelled && 
                oi.TravelPackage.EndDate > now));
            ViewBag.CancelledOrders = orders.Count(o => o.OrderItems.Any(oi => oi.IsCancelled));
            ViewBag.CompletedOrders = orders.Count(o => o.OrderItems.All(oi => 
                oi.TravelPackage != null && 
                oi.TravelPackage.EndDate <= now));

            return View(filteredOrders.ToList());
        }

        // GET: /Admin/Logout
        public IActionResult Logout()
        {
            HttpContext.Session.Clear();
            return Redirect("/Auth/Login");
        }

    }

}