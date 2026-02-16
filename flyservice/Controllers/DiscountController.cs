using flyservice.Data;
using flyservice.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace flyservice.Controllers
{
    public class DiscountController : Controller
    {
        private readonly ApplicationDbContext _context;

        public DiscountController(ApplicationDbContext context)
        {
            _context = context;
        }

        // Show all packages with discount option
        public async Task<IActionResult> Index()
        {
            var packages = await _context.TravelPackages
                .Include(p => p.Discounts)
                .ToListAsync();

            return View(packages);
        }

        // GET: Make discount for a package
        public async Task<IActionResult> Make(int id)
        {
            var pkg = await _context.TravelPackages.FindAsync(id);
            if (pkg == null) return NotFound();

            // Check if discount already exists
            var existingDiscount = await _context.Discounts
                .FirstOrDefaultAsync(d => d.TravelPackageId == id);

            Discount discount;
            if (existingDiscount != null)
            {
                // Use existing discount BUT update OriginalPrice from current package price
                existingDiscount.OriginalPrice = pkg.Price;
                existingDiscount.OriginalExtraRoomPrice = pkg.ExtraRoomPrice;
                discount = existingDiscount;
            }
            else
            {
                // Create new discount with defaults
                discount = new Discount
                {
                    TravelPackageId = pkg.Id,
                    OriginalPrice = pkg.Price,
                    OriginalExtraRoomPrice = pkg.ExtraRoomPrice,
                    ExtraRoomNewPrice = pkg.ExtraRoomPrice,
                    StartDate = DateTime.Now.Date,
                    EndDate = DateTime.Now.Date.AddDays(7)
                };
            }

            ViewBag.PackageDestination = pkg.Destination;
            ViewBag.MaxEndDate = discount.StartDate.AddDays(7).ToString("yyyy-MM-dd");
            ViewBag.HasExistingDiscount = existingDiscount != null;
            return View(discount);
        }

        // POST: Save or update discount
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Make([Bind("TravelPackageId,NewPrice,OriginalPrice,ExtraRoomNewPrice,OriginalExtraRoomPrice,StartDate,EndDate")] Discount discount)
        {
            var package = await _context.TravelPackages.FindAsync(discount.TravelPackageId);
            if (package == null) return NotFound();

            // Set original prices from package
            discount.OriginalPrice = package.Price;
            discount.OriginalExtraRoomPrice = package.ExtraRoomPrice;
            
            // Set StartDate to now if not provided
            if (discount.StartDate == default(DateTime))
            {
                discount.StartDate = DateTime.Now;
            }

            // Validate main package discount
            if (discount.NewPrice > discount.OriginalPrice)
            {
                ModelState.AddModelError("NewPrice", "Discounted price cannot be higher than the original price.");
            }

            // Validate extra room discount - use ExtraRoomNewPrice since that's what's in Bind
            if (discount.ExtraRoomNewPrice.HasValue && discount.ExtraRoomNewPrice.Value > discount.OriginalExtraRoomPrice)
            {
                ModelState.AddModelError("ExtraRoomNewPrice", "Discounted extra room price cannot be higher than the original price.");
            }

            // Also ensure ExtraRoomNewPrice is not null if you want to require it
            if (!discount.ExtraRoomNewPrice.HasValue)
            {
                // If you want to require it, add error
                ModelState.AddModelError("ExtraRoomNewPrice", "Please enter a price for extra rooms.");
            }

            // Validate that EndDate is after StartDate
            if (discount.EndDate <= discount.StartDate)
            {
                ModelState.AddModelError("EndDate", "Discount end date must be after start date.");
            }

            // Validate discount duration - maximum 7 days from StartDate (BLOCKING)
            var maxEndDate = discount.StartDate.AddDays(7);
            var daysDifference = (discount.EndDate - discount.StartDate).Days;
            if (daysDifference > 7)
            {
                ModelState.AddModelError("EndDate", $"⚠️ Error: Discount duration cannot exceed 7 days. You selected {daysDifference} days. Maximum allowed end date is {maxEndDate:yyyy-MM-dd}.");
            }

            // STOP if invalid
            if (!ModelState.IsValid)
            {
                ViewBag.PackageDestination = package.Destination;
                ViewBag.MaxEndDate = discount.StartDate.AddDays(7).ToString("yyyy-MM-dd");
                var existing = await _context.Discounts.FirstOrDefaultAsync(d => d.TravelPackageId == discount.TravelPackageId);
                ViewBag.HasExistingDiscount = existing != null;
                return View(discount);
            }

            // Check if a discount already exists for this package
            var existingDiscount = await _context.Discounts
                .FirstOrDefaultAsync(d => d.TravelPackageId == discount.TravelPackageId);

            if (existingDiscount != null)
            {
                // Update existing discount - also update OriginalPrice from current package
                existingDiscount.OriginalPrice = package.Price;
                existingDiscount.OriginalExtraRoomPrice = package.ExtraRoomPrice;
                existingDiscount.NewPrice = discount.NewPrice;
                existingDiscount.ExtraRoomNewPrice = discount.ExtraRoomNewPrice;
                existingDiscount.StartDate = discount.StartDate;
                existingDiscount.EndDate = discount.EndDate;
                existingDiscount.CreatedDate = DateTime.Now;

                _context.Discounts.Update(existingDiscount);
            }
            else
            {
                // Add new discount
                discount.CreatedDate = DateTime.Now;
                _context.Discounts.Add(discount);
            }

            await _context.SaveChangesAsync();

            TempData["Success"] = "Discount saved successfully.";

            return RedirectToAction("Index", "TravelPackages");
        }

        // POST: End discount - Update ONLY StartDate and EndDate to old dates (ignore form data)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EndDiscount(int id)
        {
            try
            {
                // Find discount directly from database
                var discount = await _context.Discounts.FindAsync(id);
                
                if (discount == null)
                {
                    TempData["Error"] = $"Discount with ID {id} not found.";
                    return RedirectToAction("Index", "TravelPackages");
                }

                // Store old dates for message
                var oldStartDate = discount.StartDate;
                var oldEndDate = discount.EndDate;

                // Set both dates to 3 days ago - OLD DATES
                // This is SEPARATE from the form - we only update dates, nothing else
                var oldDate = DateTime.Now.Date.AddDays(-3);
                discount.StartDate = oldDate;
                discount.EndDate = oldDate;
                
                // Save ONLY the date changes to database
                _context.Discounts.Update(discount);
                var result = await _context.SaveChangesAsync();

                if (result > 0)
                {
                    // Reload to verify
                    await _context.Entry(discount).ReloadAsync();
                    
                    if (discount.StartDate.Date == oldDate.Date && discount.EndDate.Date == oldDate.Date)
                    {
                        TempData["Success"] = $"Discount ended! Dates changed from {oldStartDate:yyyy-MM-dd}/{oldEndDate:yyyy-MM-dd} to {discount.StartDate:yyyy-MM-dd}/{discount.EndDate:yyyy-MM-dd}.";
                    }
                    else
                    {
                        TempData["Warning"] = $"Saved but dates don't match. Please check database.";
                    }
                }
                else
                {
                    TempData["Error"] = "Failed to save changes to database.";
                }

                return RedirectToAction("Index", "TravelPackages");
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"Error: {ex.Message}";
                return RedirectToAction("Index", "TravelPackages");
            }
        }

    }
}
