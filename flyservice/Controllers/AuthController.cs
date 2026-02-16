using flyservice.Data; // Add this for DbContext
using flyservice.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading.Tasks;

namespace FlyService.Controllers
{ 
    public class AuthController : Controller
    {
        private readonly ApplicationDbContext _context;

        public AuthController(ApplicationDbContext context)
        {
            _context = context;
        }

        // GET: /Auth/Login
        public IActionResult Login() => View();

        // POST: /Auth/Login
        [HttpPost]
        //public async Task<IActionResult> Login(string email, string password)
        //{
        //    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        //    {
        //        ViewBag.Error = "Email and password are required";
        //        return View();
        //    }

        //    var user = await _context.Users
        //        .FirstOrDefaultAsync(u => u.Email.Trim().ToLower() == email.Trim().ToLower() && u.Password == password);

        //    if (user != null)
        //    {
        //        HttpContext.Session.SetInt32("UserId", user.Id);
        //        HttpContext.Session.SetString("Username", user.Username);
        //        HttpContext.Session.SetString("UserEmail", user.Email);

        //        return RedirectToAction("Shop", "Trips");
        //    }

        //    ViewBag.Error = "Invalid email or password";
        //    return View();
        //}
        // POST: /Auth/Login
        [HttpPost]
        public async Task<IActionResult> Login(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error = "Email and password are required";
                return View();
            }

            var user = await _context.Users
                .FirstOrDefaultAsync(u =>
                    u.Email.Trim().ToLower() == email.Trim().ToLower()
                    && u.Password == password
                    && u.IsActive);

            if (user != null)
            {
                HttpContext.Session.SetInt32("UserId", user.Id);
                HttpContext.Session.SetString("Username", user.Username);
                HttpContext.Session.SetString("UserEmail", user.Email);

                // ✅ Admin flag
                HttpContext.Session.SetString("IsAdmin", user.IsAdmin ? "true" : "false");

                // ✅ Redirect based on role
                if (user.IsAdmin)
                    return RedirectToAction("Dashboard", "Admin");

                return RedirectToAction("Shop", "Trips");
            }

            ViewBag.Error = "Invalid email or password";
            return View();
        }


        // GET: /Auth/Register
        public IActionResult Register() => View();

        // POST: /Auth/Register
        [HttpPost]
        public async Task<IActionResult> Register(User model, string confirmPassword)
        {
            if (!ModelState.IsValid)
            {
                return View(model);
            }

            if (model.Password != confirmPassword)
            {
                ViewBag.Error = "Passwords do not match";
                return View(model);
            }

            if (await _context.Users.AnyAsync(u => u.Email.Trim().ToLower() == model.Email.Trim().ToLower()))
            {
                ViewBag.Error = "Email already registered";
                return View(model);
            }

            _context.Users.Add(model);
            await _context.SaveChangesAsync();

            // Auto-login
            HttpContext.Session.SetInt32("UserId", model.Id);
            HttpContext.Session.SetString("Username", model.Username);
            HttpContext.Session.SetString("UserEmail", model.Email);

            TempData["Success"] = "Registration successful! Welcome to Fly Service.";
            return RedirectToAction("Shop", "Trips");
        }

        public IActionResult Logout()
        {
            HttpContext.Session.Clear();
            return RedirectToAction("Login");
        }

        // Optional: AJAX email check
        [HttpGet]
        public async Task<IActionResult> CheckEmail(string email)
        {
            bool exists = await _context.Users
                .AnyAsync(u => u.Email.Trim().ToLower() == email.Trim().ToLower());
            return Json(new { exists });
        }
    }
}
