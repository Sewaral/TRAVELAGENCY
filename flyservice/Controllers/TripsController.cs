using flyservice.Data;
using flyservice.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic; // ADD THIS
using System.Linq;
using System.Net.Mail;
using iText.Kernel.Pdf;
using iText.Layout;
using iText.Layout.Element;




namespace flyservice.Controllers
{
    public class TripsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly ILogger<TripsController> _logger;
        //public TripsController(ApplicationDbContext context, IConfiguration configuration)
        //{
        //    _context = context;
        //    _configuration = configuration;
        //}private readonly ILogger<TripsController> _logger;

        public TripsController(ApplicationDbContext context, IConfiguration configuration, ILogger<TripsController> logger)
        {
            _context = context;
            _configuration = configuration;
            _logger = logger;
        }
        // GET: /Trips/Shop
        public async Task<IActionResult> Shop(
            string? search,
            string? country,
            PackageType? type,
            decimal? minPrice,
            decimal? maxPrice,
            DateTime? startDate,
            DateTime? endDate,
            bool discountedOnly = false,
            string? sortOrder = "date_asc"
        )
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
                return RedirectToAction("Login", "Auth");

            var now = DateTime.Now;

            // Base query
            IQueryable<TravelPackage> query = _context.TravelPackages
                .Include(p => p.Discounts)
                .Where(p => p.IsActive && p.BookingDeadline >= now);

            // Search (partial) across destination/country/description/type
            if (!string.IsNullOrWhiteSpace(search))
            {
                search = search.Trim();
                if (!string.IsNullOrWhiteSpace(search))
                {
                    search = search.Trim();

                    query = query.Where(p =>
                        p.Destination.Contains(search) ||
                        p.Country.Contains(search) ||
                        p.TripDescription.Contains(search)
                    );

                    // OPTIONAL: אם אתה רוצה לחפש גם לפי category/type (enum) בצורה בטוחה
                    if (Enum.TryParse<PackageType>(search, true, out var parsedType))
                    {
                        query = query.Where(p => p.Type == parsedType);
                    }
                }

            }

            // Filters
            if (!string.IsNullOrWhiteSpace(country))
                query = query.Where(p => p.Country.Contains(country));

            if (type.HasValue)
                query = query.Where(p => p.Type == type.Value);

            if (minPrice.HasValue)
                query = query.Where(p => p.Price >= minPrice.Value);

            if (maxPrice.HasValue)
                query = query.Where(p => p.Price <= maxPrice.Value);

            // Date range filter by trip dates
            if (startDate.HasValue)
                query = query.Where(p => p.StartDate >= startDate.Value);

            if (endDate.HasValue)
                query = query.Where(p => p.EndDate <= endDate.Value);

            // Discounted only (active discount now)
            if (discountedOnly)
            {
                query = query.Where(p => p.Discounts != null && p.Discounts.Any(d => d.StartDate <= now && d.EndDate >= now));
            }

            // Sorting
            query = sortOrder switch
            {
                "price_asc" => query.OrderBy(p => p.Price),
                "price_desc" => query.OrderByDescending(p => p.Price),

                "date_asc" => query.OrderBy(p => p.StartDate),
                "date_desc" => query.OrderByDescending(p => p.StartDate),

                "category" => query.OrderBy(p => p.Type).ThenBy(p => p.Destination),

                // Popular by number of bookings (descending)
                "popular" => query.OrderByDescending(p => _context.Bookings.Count(b => b.TravelPackageId == p.Id)),

                _ => query.OrderBy(p => p.StartDate)
            };

            var packages = await query.ToListAsync();

            // Attach active discount for view
            foreach (var package in packages)
            {
                var activeDiscount = package.Discounts?
                    .OrderByDescending(d => d.CreatedDate)
                    .FirstOrDefault(d => d.StartDate <= now && d.EndDate >= now);

                ViewData[$"ActiveDiscount_{package.Id}"] = activeDiscount;
                decimal? discountValue = null;

                // תעדכן כאן את שם השדה הנכון אחרי שתראה אותו במודל
                // בינתיים נשאיר null כדי שלא יישבר קומפילציה
                ViewData[$"DiscountValue_{package.Id}"] = discountValue;
                ViewData[$"FinalPrice_{package.Id}"] = package.Price; // ברירת מחדל

            }

            // Keep values in UI
            ViewBag.Search = search;
            ViewBag.Country = country;
            ViewBag.Type = type?.ToString();
            ViewBag.MinPrice = minPrice;
            ViewBag.MaxPrice = maxPrice;
            ViewBag.StartDate = startDate?.ToString("yyyy-MM-dd");
            ViewBag.EndDate = endDate?.ToString("yyyy-MM-dd");
            ViewBag.DiscountedOnly = discountedOnly;
            ViewBag.SortOrder = sortOrder;

            ViewBag.CartCount = await GetCartCount();
            return View(packages);
        }


        public async Task<IActionResult> Book(int id)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var package = await _context.TravelPackages
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Id == id && p.IsActive);

            if (package == null)
            {
                TempData["Error"] = "Package not found.";
                return RedirectToAction("Shop");
            }

            // Check if user can book more (max 3 active)
            var activeBookings = await GetUserActiveBookingsCount(userId.Value);
            var canBook = activeBookings < 3;

            // Get waiting list count for this package
            var waitingListCount = await _context.WaitingListEntries
                .CountAsync(w => w.TravelPackageId == id && w.IsActive);

            ViewBag.IsHoneymoon = package.Type == PackageType.Honeymoon;
            ViewBag.CanBook = canBook;
            ViewBag.UserActiveBookings = activeBookings;
            ViewBag.BookingLimit = 3;
            ViewBag.WaitingListCount = waitingListCount;
            ViewBag.EstimatedWaitTime = waitingListCount > 0 ?
                $"~{waitingListCount * 7} days" : "Unknown";
            ViewBag.PackageImage = package.ImagePath ?? "/images/default-package.jpg";
            ViewBag.Country = package.Country;
            ViewBag.StartDate = package.StartDate;
            ViewBag.EndDate = package.EndDate;
            ViewBag.TripDescription = package.TripDescription;

            var currentDiscount = package.Discounts?
                .FirstOrDefault(d => d.StartDate <= DateTime.Now && d.EndDate >= DateTime.Now);

            var viewModel = new BookingViewModel
            {
                PackageId = package.Id,
                Destination = package.Destination,
                BasePrice = package.Price,
                DiscountedPrice = currentDiscount?.NewPrice ?? package.Price,
                ExtraRoomPrice = currentDiscount?.ExtraRoomNewPrice ?? package.ExtraRoomPrice,
                AvailableRooms = package.AvailableRooms,
                HasActiveDiscount = currentDiscount != null,
                DiscountEndDate = currentDiscount?.EndDate,
                NumberOfRooms = 1,
                NumberOfPeople = 1,
                ExtraRooms = 0,
                CanBook = package.AvailableRooms > 0 && canBook
            };

            // Reviews - כל הדירוגים מופיעים מיד (ללא אישור)
            var approvedReviews = await _context.TripReviews
                .Include(r => r.User)
                .Where(r => r.TravelPackageId == id) // כל הדירוגים, ללא בדיקת IsApproved
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();

            ViewData["ApprovedReviews"] = approvedReviews;

            bool canReview = await _context.Orders
                .Include(o => o.OrderItems)
                .AnyAsync(o => o.UserId == userId && o.IsPaid && o.OrderItems.Any(oi => oi.TravelPackageId == id));

            bool alreadyReviewed = await _context.TripReviews
                .AnyAsync(r => r.UserId == userId && r.TravelPackageId == id);

            ViewBag.CanReview = canReview && !alreadyReviewed;


            return View(viewModel);
        }
        private async Task CleanupExpiredWaitingListEntries()
        {
            var expiredEntries = await _context.WaitingListEntries
                .Include(w => w.TravelPackage)
                .Where(w => w.ExpiresAt.HasValue &&
                           w.ExpiresAt < DateTime.Now &&
                           w.IsActive)
                .ToListAsync();

            foreach (var entry in expiredEntries)
            {
                if (entry.TravelPackage != null)
                {
                    // Return rooms to available pool
                    entry.TravelPackage.AvailableRooms += entry.RequestedRooms;
                }
                entry.IsActive = false;
            }

            if (expiredEntries.Any())
            {
                await _context.SaveChangesAsync();
            }
        }
        // POST: /Trips/AddToCart
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddToCart(BookingViewModel model)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            // Validate number of people vs rooms (each room = 2 people)
            int totalRooms = model.NumberOfRooms + model.ExtraRooms;
            int maxPeople = model.NumberOfRooms * 2; // Extra rooms don't count for people capacity
            
            if (model.NumberOfPeople > maxPeople)
            {
                ModelState.AddModelError("NumberOfPeople", $"Maximum {maxPeople} people allowed for {model.NumberOfRooms} room(s). Each room accommodates 2 people.");
            }

            if (model.NumberOfPeople < 1)
            {
                ModelState.AddModelError("NumberOfPeople", "At least 1 person is required.");
            }

            if (!ModelState.IsValid)
            {
                TempData["Error"] = "Please correct the errors in the form.";
                return RedirectToAction("Book", new { id = model.PackageId });
            }

            var existingItem = await _context.CartItems
                .FirstOrDefaultAsync(c => c.UserId == userId && c.TravelPackageId == model.PackageId && !c.IsWaitingListItem);

            if (existingItem != null)
            {
                existingItem.NumberOfRooms += model.NumberOfRooms;
                existingItem.ExtraRooms += model.ExtraRooms;
                existingItem.NumberOfPeople += model.NumberOfPeople;
                existingItem.Quantity += 1;

                _context.CartItems.Update(existingItem);
            }
            else
            {
                var travelPackage = await _context.TravelPackages.FirstOrDefaultAsync(p => p.Id == model.PackageId);
                if (travelPackage == null)
                {
                    TempData["Error"] = "Package not found.";
                    return RedirectToAction("Shop");
                }

                var cartItem = new CartItem
                {
                    UserId = userId.Value,
                    TravelPackageId = travelPackage.Id,
                    TravelPackage = travelPackage,
                    NumberOfRooms = model.NumberOfRooms,
                    ExtraRooms = model.ExtraRooms,
                    NumberOfPeople = model.NumberOfPeople,
                    Price = model.HasActiveDiscount ? model.DiscountedPrice : model.BasePrice,
                    Quantity = 1
                };

                await _context.CartItems.AddAsync(cartItem);
            }

            await _context.SaveChangesAsync();
            TempData["Success"] = "Trip added to cart successfully!";
            return RedirectToAction("Cart");
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveFromCart(int cartItemId)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var item = await _context.CartItems
                .Include(c => c.WaitingListEntry)
                .FirstOrDefaultAsync(c => c.Id == cartItemId && c.UserId == userId);

            if (item != null)
            {
                // If this is a waiting list item, remove from waiting list
                if (item.IsWaitingListItem && item.WaitingListEntryId.HasValue)
                {
                    var waitingEntry = await _context.WaitingListEntries
                        .FirstOrDefaultAsync(w => w.Id == item.WaitingListEntryId.Value && w.UserId == userId);

                    if (waitingEntry != null)
                    {
                        // If rooms were reserved, release them
                        if (waitingEntry.RoomReserved && waitingEntry.OfferedRooms.HasValue)
                        {
                            var package = await _context.TravelPackages.FindAsync(waitingEntry.TravelPackageId);
                            if (package != null)
                            {
                                package.AvailableRooms += waitingEntry.OfferedRooms.Value;
                            }
                        }

                        // Deactivate waiting list entry
                        waitingEntry.IsActive = false;
                        waitingEntry.CancelledAt = DateTime.Now;
                        _context.WaitingListEntries.Update(waitingEntry);

                        // Process next in waiting list if rooms were released
                        if (waitingEntry.RoomReserved && waitingEntry.OfferedRooms.HasValue)
                        {
                            var package = await _context.TravelPackages
                                .Include(p => p.WaitingList)
                                .FirstOrDefaultAsync(p => p.Id == waitingEntry.TravelPackageId);

                            if (package != null && package.WaitingList.Any(w => w.IsActive && !w.IsNotified))
                            {
                                await ProcessWaitingListForPackage(package);
                            }
                        }
                        else
                        {
                            // Update positions for remaining waiting list entries
                            await RecalculateWaitingListPositions(waitingEntry.TravelPackageId);
                        }
                    }
                }

                // Remove cart item
                _context.CartItems.Remove(item);
                await _context.SaveChangesAsync();
                TempData["Success"] = "Item removed from cart.";
            }

            return RedirectToAction("Cart");
        }

        private async Task RecalculateWaitingListPositions(int packageId)
        {
            var activeEntries = await _context.WaitingListEntries
                .Where(w => w.TravelPackageId == packageId && w.IsActive)
                .OrderBy(w => w.JoinedAt)
                .ToListAsync();

            int position = 1;
            foreach (var entry in activeEntries)
            {
                entry.PositionInQueue = position;
                _context.WaitingListEntries.Update(entry);

                // Update cart item position if exists
                var cartItem = await _context.CartItems
                    .FirstOrDefaultAsync(c => c.WaitingListEntryId == entry.Id);
                if (cartItem != null)
                {
                    cartItem.WaitingListPosition = position;
                    _context.CartItems.Update(cartItem);
                }

                position++;
            }

            await _context.SaveChangesAsync();
        }

        public async Task<IActionResult> Cart()
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            // Only include cart items whose package BookingDeadline has not passed
            var cartItems = await _context.CartItems
                .Include(c => c.TravelPackage)
                .Include(c => c.WaitingListEntry)
                .Where(c => c.UserId == userId && c.TravelPackage.BookingDeadline >= DateTime.Now) // <-- BookingDeadline check
                .ToListAsync();

            // Update waiting list positions for cart items
            foreach (var item in cartItems.Where(c => c.IsWaitingListItem && c.WaitingListEntryId.HasValue))
            {
                if (item.WaitingListEntry != null)
                {
                    item.WaitingListPosition = await _context.WaitingListEntries
                        .Where(w => w.TravelPackageId == item.TravelPackageId &&
                                    w.IsActive &&
                                    w.JoinedAt < item.WaitingListEntry.JoinedAt)
                        .CountAsync() + 1;
                }
            }

            if (!cartItems.Any())
            {
                TempData["Info"] = "Your cart is empty.";
                return View(cartItems);
            }

            ViewBag.TotalAmount = cartItems.Where(c => !c.IsWaitingListItem).Sum(c => c.TotalPrice);
            return View(cartItems);
        }


        // ============ ADD THIS MISSING METHOD ============
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> JoinWaitingListFromCart(int packageId, int requestedRooms)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            // Check if user can book more (max 3 active)
            if (!await CanUserBookMore(userId.Value))
            {
                TempData["Error"] = "You already have 3 active bookings. Complete or cancel one before joining waiting list.";
                return RedirectToAction("Cart");
            }

            var package = await _context.TravelPackages
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Id == packageId);

            if (package == null)
            {
                TempData["Error"] = "Package not found.";
                return RedirectToAction("Cart");
            }

            // Check if already in waiting list
            var existingEntry = await _context.WaitingListEntries
                .FirstOrDefaultAsync(w => w.UserId == userId.Value &&
                                         w.TravelPackageId == packageId &&
                                         w.IsActive);

            if (existingEntry != null)
            {
                TempData["Info"] = $"You're already on the waiting list for {package.Destination}.";
                return RedirectToAction("Cart");
            }

            // Get position in queue
            var queuePosition = await _context.WaitingListEntries
                .CountAsync(w => w.TravelPackageId == packageId && w.IsActive) + 1;

            // Add to waiting list
            var waitingEntry = new WaitingListEntry
            {
                UserId = userId.Value,
                TravelPackageId = packageId,
                RequestedRooms = requestedRooms,
                PositionInQueue = queuePosition,
                JoinedAt = DateTime.Now,
                IsActive = true,
                ExpiresAt = DateTime.Now.AddHours(24)
            };

            _context.WaitingListEntries.Add(waitingEntry);
            await _context.SaveChangesAsync(); // Save to get the ID

            // Find existing cart item
            var cartItem = await _context.CartItems
                .Include(c => c.TravelPackage)
                .FirstOrDefaultAsync(c => c.UserId == userId && c.TravelPackageId == packageId);

            if (cartItem == null)
            {
                // Create new cart item for waiting list
                cartItem = new CartItem
                {
                    UserId = userId.Value,
                    TravelPackageId = packageId,
                    TravelPackage = package,
                    NumberOfRooms = requestedRooms,
                    NumberOfPeople = requestedRooms * 2, // Default: 2 people per room
                    ExtraRooms = 0,
                    Price = package.Price,
                    Quantity = 1,
                    IsWaitingListItem = true,
                    WaitingListEntryId = waitingEntry.Id,
                    WaitingListPosition = queuePosition
                };
                await _context.CartItems.AddAsync(cartItem);
            }
            else
            {
                // Update existing cart item to waiting list
                cartItem.IsWaitingListItem = true;
                cartItem.WaitingListEntryId = waitingEntry.Id;
                cartItem.WaitingListPosition = queuePosition;
                cartItem.NumberOfRooms = requestedRooms;
                cartItem.NumberOfPeople = requestedRooms * 2;
                _context.CartItems.Update(cartItem);
            }

            await _context.SaveChangesAsync();

            TempData["Success"] = $"✅ You've been added to the waiting list for {package.Destination} (Position #{queuePosition}). We'll notify you when rooms become available.";
            return RedirectToAction("Cart");
        }
        // ============ END OF MISSING METHOD ============

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelWaitingList(int cartItemId, int waitingListEntryId)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            // Find and deactivate waiting list entry
            var waitingEntry = await _context.WaitingListEntries
                .FirstOrDefaultAsync(w => w.Id == waitingListEntryId &&
                                         w.UserId == userId &&
                                         w.IsActive);

            if (waitingEntry != null)
            {
                waitingEntry.IsActive = false;
                waitingEntry.CancelledAt = DateTime.Now;
                _context.WaitingListEntries.Update(waitingEntry);

                // Also remove or update the cart item
                var cartItem = await _context.CartItems.FindAsync(cartItemId);
                if (cartItem != null)
                {
                    cartItem.IsWaitingListItem = false;
                    cartItem.WaitingListEntryId = null;
                    cartItem.WaitingListPosition = null;
                    _context.CartItems.Update(cartItem);
                }

                await _context.SaveChangesAsync();
                TempData["Success"] = "Waiting list entry cancelled successfully.";
            }
            else
            {
                TempData["Error"] = "Waiting list entry not found.";
            }

            return RedirectToAction("Cart");
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CheckoutSelected(List<int> SelectedCartItemIds)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
                return RedirectToAction("Login", "Auth");

            if (SelectedCartItemIds == null || SelectedCartItemIds.Count == 0)
            {
                TempData["Error"] = "Please select at least one item.";
                return RedirectToAction("Cart");
            }

            var cartItems = await _context.CartItems
                .Include(c => c.TravelPackage)
                .Include(c => c.WaitingListEntry)
                .Where(c => SelectedCartItemIds.Contains(c.Id) &&
                            c.UserId == userId.Value)
                .ToListAsync();

            if (!cartItems.Any())
            {
                TempData["Error"] = "Invalid cart selection.";
                return RedirectToAction("Cart");
            }

            // Validate waiting list items and people/rooms ratio
            foreach (var item in cartItems)
            {
                // Validate waiting list items
                if (item.IsWaitingListItem && !item.AvailableForPurchase)
                {
                    TempData["Error"] = $"{item.TravelPackage?.Destination} is still on waiting list and not available for purchase yet.";
                    return RedirectToAction("Cart");
                }

                // Validate number of people vs rooms (each room = 2 people, extra rooms don't count)
                int maxPeopleForItem = item.NumberOfRooms * 2;
                if (item.NumberOfPeople > maxPeopleForItem)
                {
                    TempData["Error"] = $"{item.TravelPackage?.Destination}: Maximum {maxPeopleForItem} people allowed for {item.NumberOfRooms} room(s). Each room accommodates 2 people.";
                    return RedirectToAction("Cart");
                }

                if (item.NumberOfPeople < 1)
                {
                    TempData["Error"] = $"{item.TravelPackage?.Destination}: At least 1 person is required.";
                    return RedirectToAction("Cart");
                }
            }
            // Booking limit check (max active packages)
            if (!await CanUserBookMore(userId.Value, 1))
            {
                var u = await _context.Users.FindAsync(userId.Value);
                int limit = u?.MaxActiveBookings ?? 3;
                int active = await GetUserActiveBookingsCount(userId.Value);
                TempData["Error"] = $"Booking limit exceeded. You have {active} active package(s). Limit is {limit}.";
                return RedirectToAction("MyTrips");
            }
            int selectedPackages = cartItems.Count;
            if (!await CanUserBookMore(userId.Value, selectedPackages))
            {
                var u = await _context.Users.FindAsync(userId.Value);
                int limit = u?.MaxActiveBookings ?? 3;
                int active = await GetUserActiveBookingsCount(userId.Value);
                TempData["Error"] = $"Booking limit exceeded. You have {active} active package(s). Limit is {limit}.";
                return RedirectToAction("Cart");
            }


            // Create order
            var order = new Order
            {
                UserId = userId.Value,
                OrderDate = DateTime.Now,
                IsPaid = false,
                TotalAmount = cartItems.Sum(c => c.TotalPrice),
                OrderItems = new List<OrderItem>()
            };

            foreach (var cartItem in cartItems)
            {
                order.OrderItems.Add(new OrderItem
                {
                    TravelPackageId = cartItem.TravelPackageId,
                    NumberOfRooms = cartItem.NumberOfRooms,
                    ExtraRooms = cartItem.ExtraRooms,
                    NumberOfPeople = cartItem.NumberOfPeople,
                    Price = cartItem.Price,
                    ExtraRoomPrice = cartItem.TravelPackage?.ExtraRoomPrice ?? 0
                });
            }

            _context.Orders.Add(order);
            await _context.SaveChangesAsync();

            HttpContext.Session.SetInt32("CheckoutOrderId", order.Id);

            return RedirectToAction("Payment", new { id = order.Id });
        }

        [HttpGet]
        public async Task<IActionResult> Payment(int id)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var order = await _context.Orders
                .Include(o => o.User)
                .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

            if (order == null || order.IsPaid)
            {
                TempData["Error"] = "Order not found or already paid.";
                return RedirectToAction("Cart");
            }

            var model = new PaymentViewModel
            {
                OrderId = order.Id,
                TotalAmount = order.TotalAmount
            };

            return View(model);
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Payment(PaymentViewModel model)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            // Custom validation based on payment method
            if (model.PaymentMethod == "Card")
            {
                if (string.IsNullOrWhiteSpace(model.CardNumber))
                {
                    ModelState.AddModelError("CardNumber", "Card number is required.");
                }
                else if (!IsValidCardNumber(model.CardNumber))
                {
                    ModelState.AddModelError("CardNumber", "Invalid card number. Please check and try again.");
                }

                if (string.IsNullOrWhiteSpace(model.Expiry))
                {
                    ModelState.AddModelError("Expiry", "Expiry date is required.");
                }
                else if (!IsValidExpiryDate(model.Expiry))
                {
                    ModelState.AddModelError("Expiry", "Invalid or expired date. Please use MM/YY format.");
                }

                if (string.IsNullOrWhiteSpace(model.CVV))
                {
                    ModelState.AddModelError("CVV", "CVV is required.");
                }
                else if (model.CVV.Length < 3 || model.CVV.Length > 4 || !model.CVV.All(char.IsDigit))
                {
                    ModelState.AddModelError("CVV", "CVV must be 3 or 4 digits.");
                }
            }
            else if (model.PaymentMethod == "PayPal")
            {
                if (string.IsNullOrWhiteSpace(model.PayPalEmail))
                {
                    ModelState.AddModelError("PayPalEmail", "PayPal email is required.");
                }
                else if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(model.PayPalEmail))
                {
                    ModelState.AddModelError("PayPalEmail", "Invalid email address.");
                }
            }
            else
            {
                ModelState.AddModelError("PaymentMethod", "Please select a valid payment method.");
            }

            if (!ModelState.IsValid)
            {
                // Reload order for view
                var orderForView = await _context.Orders
                    .Include(o => o.OrderItems)
                    .ThenInclude(i => i.TravelPackage)
                    .Include(o => o.User)
                    .FirstOrDefaultAsync(o => o.Id == model.OrderId && o.UserId == userId);

                if (orderForView != null)
                {
                    model.TotalAmount = orderForView.TotalAmount;
                }
                return View(model);
            }

            var order = await _context.Orders
                .Include(o => o.OrderItems)
                .ThenInclude(i => i.TravelPackage)
                .Include(o => o.User)
                .FirstOrDefaultAsync(o => o.Id == model.OrderId && o.UserId == userId);

            var bookingUser = order?.User ?? await _context.Users.FindAsync(userId.Value);
            int bookingLimit = bookingUser?.MaxActiveBookings ?? 3;
            int activePackages = await GetUserActiveBookingsCount(userId.Value);

            if (order == null)
            {
                TempData["Error"] = "Order not found.";
                return RedirectToAction("Cart");
            }

            if (order.IsPaid)
            {
                TempData["Error"] = "Order already paid.";
                return RedirectToAction("Cart");
            }

            int thisOrderPackages = order.OrderItems.Count(oi => !oi.IsCancelled
                                                               && oi.TravelPackage != null
                                                               && oi.TravelPackage.EndDate > DateTime.Now);

            if (activePackages + thisOrderPackages > bookingLimit)
            {
                await CreateNotification(
                    userId.Value,
                    "Booking Limit Exceeded",
                    $"You have reached your booking limit. You currently have {activePackages} active package(s), and the limit is {bookingLimit}. Please complete or cancel an existing booking before making a new one.",
                    NotificationType.Warning,
                    null,
                    "BookingLimit"
                );
                TempData["Error"] = $"Booking limit exceeded. You already have {activePackages} active package(s). Limit is {bookingLimit}.";
                return RedirectToAction("Cart");
            }

            // Critical: Check room availability again before payment
            // If no rooms - add to waiting list instead of failing
            var itemsToMoveToWaitingList = new List<OrderItem>();
            
            foreach (var item in order.OrderItems)
            {
                // Check if this was from waiting list (already reserved)
                var cartItem = await _context.CartItems
                    .FirstOrDefaultAsync(c => c.UserId == userId &&
                                             c.TravelPackageId == item.TravelPackageId &&
                                             c.IsWaitingListItem &&
                                             c.AvailableForPurchase == true);

                // Only check room availability if this was NOT from waiting list
                if (cartItem == null && item.TravelPackage.AvailableRooms < item.NumberOfRooms)
                {
                    // No rooms available - add to waiting list
                    var existingWaitingEntry = await _context.WaitingListEntries
                        .FirstOrDefaultAsync(w => w.UserId == userId.Value &&
                                                 w.TravelPackageId == item.TravelPackageId &&
                                                 w.IsActive);

                    if (existingWaitingEntry == null)
                    {
                        var queuePosition = await _context.WaitingListEntries
                            .CountAsync(w => w.TravelPackageId == item.TravelPackageId && w.IsActive) + 1;

                        var waitingEntry = new WaitingListEntry
                        {
                            UserId = userId.Value,
                            TravelPackageId = item.TravelPackageId,
                            RequestedRooms = item.NumberOfRooms,
                            PositionInQueue = queuePosition,
                            JoinedAt = DateTime.Now,
                            IsActive = true,
                            ExpiresAt = DateTime.Now.AddHours(24)
                        };

                        _context.WaitingListEntries.Add(waitingEntry);
                        await _context.SaveChangesAsync();

                        // Update cart item
                        var userCartItem = await _context.CartItems
                            .FirstOrDefaultAsync(c => c.UserId == userId && c.TravelPackageId == item.TravelPackageId);
                        
                        if (userCartItem != null)
                        {
                            userCartItem.IsWaitingListItem = true;
                            userCartItem.WaitingListEntryId = waitingEntry.Id;
                            userCartItem.WaitingListPosition = queuePosition;
                            _context.CartItems.Update(userCartItem);
                        }

                        await SendWaitingListJoinEmail(userId.Value, item.TravelPackage, queuePosition);
                        itemsToMoveToWaitingList.Add(item);
                    }
                }
            }

            // If all items need to go to waiting list, cancel order and redirect
            if (itemsToMoveToWaitingList.Count == order.OrderItems.Count)
            {
                _context.Orders.Remove(order);
                await _context.SaveChangesAsync();
                
                // Create notification
                await CreateNotification(
                    userId.Value,
                    "Added to Waiting List",
                    "No rooms available for selected packages. You've been added to the waiting list. We'll notify you when rooms become available!",
                    NotificationType.WaitingList,
                    null,
                    "Order"
                );
                
                TempData["Info"] = "No rooms available for selected packages. You've been added to the waiting list. We'll notify you when rooms become available!";
                return RedirectToAction("Cart");
            }

            // Remove items that need to go to waiting list from order
            foreach (var item in itemsToMoveToWaitingList)
            {
                order.OrderItems.Remove(item);
            }
            
            // Recalculate total
            order.TotalAmount = order.OrderItems.Sum(oi => oi.Price * oi.NumberOfRooms);

            if (itemsToMoveToWaitingList.Any())
            {
                await _context.SaveChangesAsync();
                TempData["Info"] = $"Some packages were moved to waiting list. Continuing payment for available items.";
            }

            // Process payment - check room availability first
            var itemsToProcess = new List<OrderItem>();
            var itemsMovedToWaitingList = new List<OrderItem>();

            foreach (var item in order.OrderItems)
            {
                // Check if this was from waiting list (already reserved)
                var cartItem = await _context.CartItems
                    .FirstOrDefaultAsync(c => c.UserId == userId &&
                                             c.TravelPackageId == item.TravelPackageId &&
                                             c.IsWaitingListItem &&
                                             c.AvailableForPurchase == true);

                // If from waiting list, rooms are already reserved - process payment
                if (cartItem != null)
                {
                    // Validate number of people vs rooms (each room = 2 people, extra rooms don't count)
                    int maxPeopleForItem = item.NumberOfRooms * 2;
                    if (item.NumberOfPeople > maxPeopleForItem)
                    {
                        await CreateNotification(
                            userId.Value,
                            "Invalid Number of People",
                            $"{item.TravelPackage.Destination}: Maximum {maxPeopleForItem} people allowed for {item.NumberOfRooms} room(s). Each room accommodates 2 people.",
                            NotificationType.Error,
                            item.TravelPackageId,
                            "TravelPackage"
                        );
                        TempData["Error"] = $"{item.TravelPackage.Destination}: Maximum {maxPeopleForItem} people allowed for {item.NumberOfRooms} room(s). Each room accommodates 2 people.";
                        return RedirectToAction("Cart");
                    }

                    if (item.NumberOfPeople < 1)
                    {
                        TempData["Error"] = $"{item.TravelPackage.Destination}: At least 1 person is required.";
                        return RedirectToAction("Cart");
                    }

                    itemsToProcess.Add(item);
                    
                    // Mark waiting list entry as completed (purchased)
                    var waitingListEntry = await _context.WaitingListEntries
                        .FirstOrDefaultAsync(w => w.UserId == userId &&
                                                 w.TravelPackageId == item.TravelPackageId &&
                                                 w.IsActive);

                    if (waitingListEntry != null)
                    {
                        waitingListEntry.IsActive = false;
                        waitingListEntry.CancelledAt = DateTime.Now;
                        _context.WaitingListEntries.Update(waitingListEntry);
                    }

                    // Release reserved rooms back to available (they were reserved for waiting list)
                    // But we don't reduce AvailableRooms here because the rooms were already reserved
                    // The rooms stay reserved until payment completes
                    continue; // Skip to next item - don't check room availability again
                }

                // Validate number of people vs rooms (each room = 2 people, extra rooms don't count)
                int maxPeopleForItemRegular = item.NumberOfRooms * 2;
                if (item.NumberOfPeople > maxPeopleForItemRegular)
                {
                    await CreateNotification(
                        userId.Value,
                        "Invalid Number of People",
                        $"{item.TravelPackage.Destination}: Maximum {maxPeopleForItemRegular} people allowed for {item.NumberOfRooms} room(s). Each room accommodates 2 people.",
                        NotificationType.Error,
                        item.TravelPackageId,
                        "TravelPackage"
                    );
                    TempData["Error"] = $"{item.TravelPackage.Destination}: Maximum {maxPeopleForItemRegular} people allowed for {item.NumberOfRooms} room(s). Each room accommodates 2 people.";
                    return RedirectToAction("Cart");
                }

                if (item.NumberOfPeople < 1)
                {
                    await CreateNotification(
                        userId.Value,
                        "Invalid Number of People",
                        $"{item.TravelPackage.Destination}: At least 1 person is required.",
                        NotificationType.Error,
                        item.TravelPackageId,
                        "TravelPackage"
                    );
                    TempData["Error"] = $"{item.TravelPackage.Destination}: At least 1 person is required.";
                    return RedirectToAction("Cart");
                }

                // If NOT from waiting list - check room availability
                if (item.TravelPackage.AvailableRooms >= item.NumberOfRooms)
                {
                    // Rooms available - process payment
                    itemsToProcess.Add(item);
                    item.TravelPackage.AvailableRooms -= item.NumberOfRooms;
                }
                else
                {
                    // No rooms available - add to waiting list FOR THIS SPECIFIC PACKAGE
                    // Each package has its own separate waiting list (based on TravelPackageId)
                    var existingWaitingEntry = await _context.WaitingListEntries
                        .FirstOrDefaultAsync(w => w.UserId == userId.Value &&
                                                 w.TravelPackageId == item.TravelPackageId && // Package-specific
                                                 w.IsActive);

                    if (existingWaitingEntry == null)
                    {
                        // Queue position for THIS SPECIFIC PACKAGE only
                        // Each package has its own separate waiting list
                        var queuePosition = await _context.WaitingListEntries
                            .Where(w => w.TravelPackageId == item.TravelPackageId && w.IsActive) // Package-specific
                            .CountAsync() + 1;

                        var waitingEntry = new WaitingListEntry
                        {
                            UserId = userId.Value,
                            TravelPackageId = item.TravelPackageId,
                            RequestedRooms = item.NumberOfRooms,
                            PositionInQueue = queuePosition,
                            JoinedAt = DateTime.Now,
                            IsActive = true,
                            ExpiresAt = DateTime.Now.AddHours(24)
                        };

                        _context.WaitingListEntries.Add(waitingEntry);
                        await _context.SaveChangesAsync();

                        // Update cart item
                        var userCartItem = await _context.CartItems
                            .FirstOrDefaultAsync(c => c.UserId == userId && c.TravelPackageId == item.TravelPackageId);
                        
                        if (userCartItem != null)
                        {
                            userCartItem.IsWaitingListItem = true;
                            userCartItem.WaitingListEntryId = waitingEntry.Id;
                            userCartItem.WaitingListPosition = queuePosition;
                            _context.CartItems.Update(userCartItem);
                        }

                        await SendWaitingListJoinEmail(userId.Value, item.TravelPackage, queuePosition);
                        
                        // Create notification
                        await CreateNotification(
                            userId.Value,
                            "Added to Waiting List",
                            $"No rooms available for {item.TravelPackage.Destination}. You've been added to the waiting list (Position #{queuePosition}). We'll notify you when rooms become available!",
                            NotificationType.WaitingList,
                            item.TravelPackageId,
                            "TravelPackage"
                        );
                    }
                    
                    itemsMovedToWaitingList.Add(item);
                }
            }

            // If all items moved to waiting list, cancel order
            if (itemsMovedToWaitingList.Count == order.OrderItems.Count)
            {
                _context.Orders.Remove(order);
                await _context.SaveChangesAsync();
                
                // Create notification
                await CreateNotification(
                    userId.Value,
                    "Added to Waiting List",
                    "No rooms available for selected packages. You've been added to the waiting list. We'll notify you when rooms become available!",
                    NotificationType.WaitingList,
                    null,
                    "Order"
                );
                
                TempData["Info"] = "No rooms available for selected packages. You've been added to the waiting list. We'll notify you when rooms become available!";
                return RedirectToAction("Cart");
            }

            // Remove items that went to waiting list from order
            foreach (var item in itemsMovedToWaitingList)
            {
                order.OrderItems.Remove(item);
            }
            
            // Recalculate total
            order.TotalAmount = order.OrderItems.Sum(oi => oi.Price * oi.NumberOfRooms);

            if (itemsMovedToWaitingList.Any())
            {
                await _context.SaveChangesAsync();
                TempData["Info"] = $"Some packages were moved to waiting list. Continuing payment for available items.";
            }

            // Remove cart items associated with this order
            var cartItemsToRemove = await _context.CartItems
                .Where(c => c.UserId == userId &&
                           order.OrderItems.Select(oi => oi.TravelPackageId).Contains(c.TravelPackageId))
                .ToListAsync();

            _context.CartItems.RemoveRange(cartItemsToRemove);

            // Mark order as paid
            order.IsPaid = true;
            order.PaymentDate = DateTime.Now;

            await _context.SaveChangesAsync();

            // Send confirmation email
            await SendPaymentConfirmationEmail(order, model.PaymentMethod);

            // After successful payment, check if we need to notify next in waiting list
            // This happens when rooms were reduced, potentially making rooms available for others
            foreach (var item in order.OrderItems)
            {
                // Reload package to get current room count
                var package = await _context.TravelPackages
                    .Include(p => p.WaitingList)
                    .FirstOrDefaultAsync(p => p.Id == item.TravelPackageId);

                if (package != null && package.WaitingList.Any(w => w.IsActive && !w.IsNotified))
                {
                    // Process waiting list for this package
                    await ProcessWaitingListForPackage(package);
                }
            }

            // Clear checkout session
            HttpContext.Session.Remove("CheckoutOrderId");

            return RedirectToAction("OrderConfirmation", new { id = order.Id });
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BuyNowDirect(BookingViewModel model)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            if (!ModelState.IsValid)
            {
                TempData["Error"] = "Please correct the errors in the form.";
                return RedirectToAction("Book", new { id = model.PackageId });
            }

            var package = await _context.TravelPackages.FirstOrDefaultAsync(p => p.Id == model.PackageId);

            if (package == null)
            {
                TempData["Error"] = "Package not found.";
                return RedirectToAction("Shop");
            }

            // Check room availability (but don't reduce yet!)
            var totalRoomsNeeded = model.NumberOfRooms + model.ExtraRooms;
            if (package.AvailableRooms < totalRoomsNeeded)
            {
                await CreateNotification(
                    userId.Value,
                    "No Rooms Available",
                    $"Unfortunately, there are not enough rooms available for {package.Destination}. Only {package.AvailableRooms} room(s) left, but you requested {totalRoomsNeeded}. Please try joining the waiting list or select a different package.",
                    NotificationType.Warning,
                    package.Id,
                    "TravelPackage"
                );
                TempData["Error"] = $"Not enough rooms available. Only {package.AvailableRooms} rooms left.";
                return RedirectToAction("Book", new { id = model.PackageId });
            }
    // Booking limit check (max active packages)
            if (!await CanUserBookMore(userId.Value, 1))
            {
                var u = await _context.Users.FindAsync(userId.Value);
                int limit = u?.MaxActiveBookings ?? 3;
                int active = await GetUserActiveBookingsCount(userId.Value);
                await CreateNotification(
                    userId.Value,
                    "Booking Limit Exceeded",
                    $"You have reached your booking limit. You currently have {active} active package(s), and the limit is {limit}. Please complete or cancel an existing booking before making a new one.",
                    NotificationType.Warning,
                    null,
                    "BookingLimit"
                );
                TempData["Error"] = $"Booking limit exceeded. You have {active} active package(s). Limit is {limit}.";
                return RedirectToAction("MyTrips");
            }
            // Create order (rooms NOT reduced yet)
            var order = new Order
            {
                UserId = userId.Value,
                OrderDate = DateTime.Now,
                IsPaid = false,
                TotalAmount = model.TotalPrice,
                OrderItems = new List<OrderItem>
        {
            new OrderItem
            {
                TravelPackageId = package.Id,
                NumberOfRooms = model.NumberOfRooms + model.ExtraRooms,
                Price = model.HasActiveDiscount ? model.DiscountedPrice : model.BasePrice
            }
        }
            };
        


            _context.Orders.Add(order);
            await _context.SaveChangesAsync();

            return RedirectToAction("Payment", new { id = order.Id });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BuyNow(int id)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var package = await _context.TravelPackages.FirstOrDefaultAsync(p => p.Id == id);

            if (package == null)
            {
                TempData["Error"] = "Package not found.";
                return RedirectToAction("Shop");
            }

            // Check if rooms exist (but don't reduce yet!)
            if (package.AvailableRooms <= 0)
            {
                await CreateNotification(
                    userId.Value,
                    "No Rooms Available",
                    $"Unfortunately, there are no rooms available for {package.Destination} at this time. Please try joining the waiting list or select a different package.",
                    NotificationType.Warning,
                    package.Id,
                    "TravelPackage"
                );
                TempData["Error"] = "No rooms available.";
                return RedirectToAction("Shop");
            }
            // Booking limit check (max active packages)
            if (!await CanUserBookMore(userId.Value, 1))
            {
                var u = await _context.Users.FindAsync(userId.Value);
                int limit = u?.MaxActiveBookings ?? 3;
                int active = await GetUserActiveBookingsCount(userId.Value);
                await CreateNotification(
                    userId.Value,
                    "Booking Limit Exceeded",
                    $"You have reached your booking limit. You currently have {active} active package(s), and the limit is {limit}. Please complete or cancel an existing booking before making a new one.",
                    NotificationType.Warning,
                    null,
                    "BookingLimit"
                );
                TempData["Error"] = $"Booking limit exceeded. You have {active} active package(s). Limit is {limit}.";
                return RedirectToAction("MyTrips");
            }


            // Create order (rooms NOT reduced yet)
            var order = new Order
            {
                UserId = userId.Value,
                OrderDate = DateTime.Now,
                IsPaid = false,
                TotalAmount = package.Price,
                OrderItems = new List<OrderItem>
        {
            new OrderItem
            {
                TravelPackageId = package.Id,
                NumberOfRooms = 1,
                Price = package.Price
            }
        }
            };

            _context.Orders.Add(order);
            await _context.SaveChangesAsync();

            return RedirectToAction("Payment", new { id = order.Id });
        }


        private async Task<int> GetUserActiveBookingsCount(int userId)
        {
            // Count *packages* (OrderItems), not Orders, and ignore cancelled ones.
            return await _context.OrderItems
                .CountAsync(oi => oi.Order.UserId == userId
                                  && oi.Order.IsPaid
                                  && !oi.IsCancelled
                                  && oi.TravelPackage.EndDate > DateTime.Now);
        }

        private async Task<bool> CanUserBookMore(int userId, int additionalPackages = 1)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null) return false;

            var activePackages = await GetUserActiveBookingsCount(userId);
            return activePackages + additionalPackages <= user.MaxActiveBookings; // ברירת מחדל 3
        }

        // Helper method to create notifications
        private async Task CreateNotification(int userId, string title, string message, NotificationType type, int? relatedEntityId = null, string? relatedEntityType = null)
        {
            try
            {
                var notification = new Notification
                {
                    UserId = userId,
                    Title = title,
                    Message = message,
                    Type = type,
                    IsRead = false,
                    CreatedAt = DateTime.Now,
                    RelatedEntityId = relatedEntityId,
                    RelatedEntityType = relatedEntityType
                };

                _context.Notifications.Add(notification);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating notification for user {UserId}", userId);
                // Don't throw - notifications are not critical
            }
        }

        // Helper method to validate card number using Luhn algorithm
        private bool IsValidCardNumber(string cardNumber)
        {
            if (string.IsNullOrWhiteSpace(cardNumber))
                return false;

            // Remove spaces and non-digits
            string digitsOnly = cardNumber.Replace(" ", "").Replace("-", "");
            
            if (digitsOnly.Length < 13 || digitsOnly.Length > 19)
                return false;

            // Luhn algorithm
            int sum = 0;
            bool isEven = false;

            for (int i = digitsOnly.Length - 1; i >= 0; i--)
            {
                if (!char.IsDigit(digitsOnly[i]))
                    return false;

                int digit = int.Parse(digitsOnly[i].ToString());

                if (isEven)
                {
                    digit *= 2;
                    if (digit > 9)
                        digit -= 9;
                }

                sum += digit;
                isEven = !isEven;
            }

            return sum % 10 == 0;
        }

        // Helper method to validate expiry date (MM/YY format)
        private bool IsValidExpiryDate(string expiry)
        {
            if (string.IsNullOrWhiteSpace(expiry))
                return false;

            // Remove any slashes and spaces
            string cleanExpiry = expiry.Replace("/", "").Replace(" ", "");

            if (cleanExpiry.Length != 4)
                return false;

            if (!int.TryParse(cleanExpiry.Substring(0, 2), out int month) ||
                !int.TryParse(cleanExpiry.Substring(2, 2), out int year))
                return false;

            // Validate month
            if (month < 1 || month > 12)
                return false;

            // Validate year (assuming 20XX format)
            int currentYear = DateTime.Now.Year % 100;
            int currentMonth = DateTime.Now.Month;

            if (year < currentYear || (year == currentYear && month < currentMonth))
                return false;

            // Check if not too far in the future (e.g., max 10 years)
            if (year > currentYear + 10)
                return false;

            return true;
        }

        private async Task AddToWaitingList(int userId, int packageId, int requestedRooms)
        {
            // Check if already in waiting list
            var existing = await _context.WaitingListEntries
                .FirstOrDefaultAsync(w => w.UserId == userId &&
                                         w.TravelPackageId == packageId &&
                                         w.IsActive);

            if (existing != null)
            {
                existing.RequestedRooms = requestedRooms;
                existing.JoinedAt = DateTime.Now;
            }
            else
            {
                // Get position in queue
                var queuePosition = await _context.WaitingListEntries
                    .CountAsync(w => w.TravelPackageId == packageId && w.IsActive) + 1;

                var waitingEntry = new WaitingListEntry
                {
                    UserId = userId,
                    TravelPackageId = packageId,
                    RequestedRooms = requestedRooms,
                    PositionInQueue = queuePosition,
                    JoinedAt = DateTime.Now,
                    IsActive = true,
                    ExpiresAt = DateTime.Now.AddHours(24) // 24-hour expiry
                };

                _context.WaitingListEntries.Add(waitingEntry);
            }

            await _context.SaveChangesAsync();
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> JoinWaitingList(int packageId, int requestedRooms)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (!userId.HasValue)
                return RedirectToAction("Login", "Auth");

            // Check if user can book more (max 3 active)
            if (!await CanUserBookMore(userId.Value))
            {
                await CreateNotification(
                    userId.Value,
                    "Cannot Join Waiting List",
                    "You already have 3 active bookings. Please complete or cancel one before joining the waiting list.",
                    NotificationType.Warning,
                    packageId,
                    "TravelPackage"
                );
                TempData["Error"] = "You already have 3 active bookings. Complete or cancel one before joining waiting list.";
                return RedirectToAction("Book", new { id = packageId });
            }

            var package = await _context.TravelPackages
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Id == packageId);

            if (package == null)
            {
                TempData["Error"] = "Package not found.";
                return RedirectToAction("Shop");
            }

            // Check if rooms are available - if yes, suggest booking directly (but still allow waiting list if user wants)
            // Note: We allow joining waiting list even if rooms are available, in case user wants to wait for better timing

            // Check for existing waiting list entry (active or inactive)
            var existingEntry = await _context.WaitingListEntries
                .FirstOrDefaultAsync(w =>
                    w.UserId == userId.Value &&
                    w.TravelPackageId == packageId &&
                    w.IsActive);

            if (existingEntry != null)
            {
                TempData["Info"] = $"You're already on the waiting list for {package.Destination} (Position #{existingEntry.PositionInQueue}).";
                return RedirectToAction("Book", new { id = packageId });
            }

            // If user had a cancelled/inactive waiting list entry, remove it completely
            // This allows them to join again as a new entry
            var inactiveEntries = await _context.WaitingListEntries
                .Where(w => w.UserId == userId.Value &&
                           w.TravelPackageId == packageId &&
                           !w.IsActive)
                .ToListAsync();

            if (inactiveEntries.Any())
            {
                // Remove associated cart items
                foreach (var inactiveEntry in inactiveEntries)
                {
                    var cartItems = await _context.CartItems
                        .Where(c => c.WaitingListEntryId == inactiveEntry.Id && c.UserId == userId.Value)
                        .ToListAsync();
                    _context.CartItems.RemoveRange(cartItems);
                }

                // Remove inactive waiting list entries
                _context.WaitingListEntries.RemoveRange(inactiveEntries);
                await _context.SaveChangesAsync();
            }

            // Recalculate positions for remaining entries
            await RecalculateWaitingListPositions(packageId);

            // Validate requested rooms
            if (requestedRooms < 1)
            {
                TempData["Error"] = "At least 1 room is required.";
                return RedirectToAction("Book", new { id = packageId });
            }

            // Queue position - count only active entries FOR THIS SPECIFIC PACKAGE
            // This ensures each package has its own separate waiting list
            int position = await _context.WaitingListEntries
                .Where(w => w.TravelPackageId == packageId && w.IsActive)
                .CountAsync() + 1;

            // Create waiting list entry - linked to specific package
            var waitingEntry = new WaitingListEntry
            {
                UserId = userId.Value,
                TravelPackageId = packageId, // Each package has its own waiting list
                RequestedRooms = requestedRooms,
                PositionInQueue = position,
                JoinedAt = DateTime.Now,
                IsActive = true,
                ExpiresAt = DateTime.Now.AddHours(24)
            };

            _context.WaitingListEntries.Add(waitingEntry);
            await _context.SaveChangesAsync(); // get ID

            // Create notification for joining waiting list
            await CreateNotification(
                userId.Value,
                "Added to Waiting List",
                $"You've been added to the waiting list for {package.Destination}. Your position in queue is #{position}. We'll notify you when rooms become available!",
                NotificationType.WaitingList,
                packageId,
                "TravelPackage"
            );

            // Check if cart item already exists
            var existingCartItem = await _context.CartItems
                .FirstOrDefaultAsync(c => c.UserId == userId.Value && c.TravelPackageId == packageId);

            if (existingCartItem == null)
            {
                // Create new cart item for waiting list
                var activeDiscount = package.Discounts?
                    .OrderByDescending(d => d.CreatedDate)
                    .FirstOrDefault(d => d.StartDate <= DateTime.Now && d.EndDate >= DateTime.Now);
                var priceToUse = activeDiscount?.NewPrice ?? package.Price;

                var cartItem = new CartItem
                {
                    UserId = userId.Value,
                    TravelPackageId = packageId,
                    NumberOfRooms = requestedRooms,
                    NumberOfPeople = requestedRooms * 2,
                    ExtraRooms = 0,
                    Price = priceToUse,
                    Quantity = 1,
                    IsWaitingListItem = true,
                    WaitingListEntryId = waitingEntry.Id,
                    WaitingListPosition = position
                };

                _context.CartItems.Add(cartItem);
            }
            else
            {
                // Update existing cart item to waiting list
                existingCartItem.IsWaitingListItem = true;
                existingCartItem.WaitingListEntryId = waitingEntry.Id;
                existingCartItem.WaitingListPosition = position;
                existingCartItem.NumberOfRooms = requestedRooms;
                existingCartItem.NumberOfPeople = requestedRooms * 2;
                _context.CartItems.Update(existingCartItem);
            }

            await _context.SaveChangesAsync();

            // Send waiting list notification email
            await SendWaitingListJoinEmail(userId.Value, package, position);

            TempData["Success"] = $"✅ You've been added to the waiting list for {package.Destination} (Position #{position}). We'll notify you when rooms become available!";

            return RedirectToAction("Book", new { id = packageId });
        }

        public async Task<IActionResult> OrderConfirmation(int id)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var order = await _context.Orders
                .Include(o => o.OrderItems)
                .ThenInclude(i => i.TravelPackage)
                .FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId);

            if (order == null)
            {
                TempData["Error"] = "Order not found.";
                return RedirectToAction("Shop");
            }

            if (TempData["PaymentMessage"] != null)
            {
                ViewBag.PaymentMessage = TempData["PaymentMessage"];
            }

            return View(order);
        }

        private async Task<int> GetCartCount()
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return 0;

            return await _context.CartItems
                .Where(c => c.UserId == userId)
                .SumAsync(c => c.Quantity);
        }


        private async Task SendPaymentConfirmationEmail(Order order, string paymentMethodUsed)
        {
            if (order?.User == null || string.IsNullOrWhiteSpace(order.User.Email))
                return;

            var smtp = _configuration.GetSection("Smtp");
 var pass = smtp["Password"]?.Replace(" ", ""); // חשוב
            var host = smtp["Host"];
            var portStr = smtp["Port"];
            var fromEmail = smtp["Email"];
            var password = smtp["Password"];

            if (string.IsNullOrWhiteSpace(host) ||
                string.IsNullOrWhiteSpace(portStr) ||
                string.IsNullOrWhiteSpace(fromEmail) ||
                string.IsNullOrWhiteSpace(pass))
            {
                // כדי שלא “ישתוק” אם חסר משהו בקונפיג
                Console.WriteLine("SMTP config missing. Check appsettings.json -> Smtp section.");
                return;
            }

            if (!int.TryParse(portStr, out int port))
            {
                Console.WriteLine("SMTP Port is invalid. Check appsettings.json -> Smtp:Port");
                return;
            }

            try
            {


                using var client = new SmtpClient(smtp["Host"], int.Parse(smtp["Port"]))
                {
                    EnableSsl = true,
                    UseDefaultCredentials = false, // חשוב מאוד
                    Credentials = new System.Net.NetworkCredential(smtp["Email"], pass),
                    DeliveryMethod = SmtpDeliveryMethod.Network,
                    Timeout = 15000
                };


                // מומלץ: להבטיח שה-order כולל OrderItems + TravelPackage (אצלך זה כבר Included ב-Payment)
                var itemsHtml = (order.OrderItems ?? new List<OrderItem>())
                    .Select(oi => $@"
                <div style='background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); padding: 20px; border-radius: 12px; margin-bottom: 15px; color: white;'>
                    <div style='display: flex; justify-content: space-between; align-items: center; margin-bottom: 10px;'>
                        <h3 style='margin: 0; color: white; font-size: 1.3rem;'>
                            <i class='bi bi-geo-alt-fill' style='margin-right: 8px;'></i>
                            {oi.TravelPackage?.Destination ?? "Trip"}
                        </h3>
                    </div>
                    <div style='background: rgba(255,255,255,0.2); padding: 12px; border-radius: 8px; margin-top: 10px;'>
                        <p style='margin: 5px 0;'><strong>📍 Destination:</strong> {oi.TravelPackage?.Destination ?? "N/A"}</p>
                        <p style='margin: 5px 0;'><strong>🏨 Rooms:</strong> {oi.NumberOfRooms} {(oi.NumberOfRooms == 1 ? "Room" : "Rooms")}</p>
                        <p style='margin: 5px 0;'><strong>👥 People:</strong> {oi.NumberOfPeople} {(oi.NumberOfPeople == 1 ? "Person" : "People")}</p>
                        {(oi.ExtraRooms > 0 ? $@"<p style='margin: 5px 0;'><strong>➕ Extra Rooms:</strong> {oi.ExtraRooms}</p>" : "")}
                        {(oi.TravelPackage != null ? $@"<p style='margin: 5px 0;'><strong>📅 Trip Date:</strong> {oi.TravelPackage.StartDate:MMMM dd, yyyy} - {oi.TravelPackage.EndDate:MMMM dd, yyyy}</p>" : "")}
                        <p style='margin: 5px 0; font-size: 1.1rem;'><strong>💰 Price:</strong> ${oi.Price.ToString("N2")}</p>
                    </div>
                </div>")
                    .ToList();

                using var message = new MailMessage
                {
                    From = new MailAddress(fromEmail, "FlyService ✈"),
                    Subject = $"✅ Payment Confirmed - Order #{order.Id}",
                    IsBodyHtml = true,
                    Body = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin: 0; padding: 0; font-family: -apple-system, BlinkMacSystemFont, ''Segoe UI'', Roboto, ''Helvetica Neue'', Arial, sans-serif; background-color: #f5f7fa;'>
    <div style='max-width: 650px; margin: 0 auto; background-color: #ffffff;'>
        <!-- Header -->
        <div style='background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); padding: 40px 30px; text-align: center; border-radius: 0;'>
            <h1 style='color: white; margin: 0; font-size: 2rem; font-weight: 700;'>
                ✈️ Payment Confirmed
            </h1>
            <p style='color: rgba(255,255,255,0.9); margin: 10px 0 0 0; font-size: 1.1rem;'>Thank you for your booking!</p>
        </div>

        <!-- Content -->
        <div style='padding: 40px 30px;'>
            <!-- Order Summary -->
            <div style='background: linear-gradient(135deg, #f8f9fa 0%, #e9ecef 100%); padding: 25px; border-radius: 12px; margin-bottom: 30px; border-left: 4px solid #667eea;'>
                <h2 style='color: #2d3748; margin-top: 0; margin-bottom: 20px; font-size: 1.5rem;'>
                    <i class='bi bi-receipt' style='margin-right: 8px; color: #667eea;'></i>
                    Order Summary
                </h2>
                <div style='display: grid; grid-template-columns: 1fr 1fr; gap: 15px;'>
                    <div>
                        <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>Order ID:</strong></p>
                        <p style='margin: 8px 0; font-size: 1.2rem; color: #667eea; font-weight: 700;'>#{order.Id}</p>
                    </div>
                    <div>
                        <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>Payment Method:</strong></p>
                        <p style='margin: 8px 0; font-size: 1.1rem; color: #2d3748;'>{paymentMethodUsed}</p>
                    </div>
                    <div>
                        <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>Payment Date:</strong></p>
                        <p style='margin: 8px 0; font-size: 1.1rem; color: #2d3748;'>{DateTime.Now:MMMM dd, yyyy 'at' HH:mm}</p>
                    </div>
                    <div>
                        <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>Total Amount:</strong></p>
                        <p style='margin: 8px 0; font-size: 1.3rem; color: #667eea; font-weight: 700;'>${order.TotalAmount.ToString("N2")}</p>
                    </div>
                </div>
            </div>

            <!-- Booking Details -->
            <h2 style='color: #2d3748; margin-bottom: 20px; font-size: 1.5rem;'>
                <i class='bi bi-calendar-check' style='margin-right: 8px; color: #667eea;'></i>
                Your Booking Details
            </h2>
            {string.Join("", itemsHtml)}

            <!-- Security Note -->
            <div style='background: linear-gradient(135deg, #e8f5e9 0%, #c8e6c9 100%); padding: 20px; border-radius: 12px; margin-top: 30px; border-left: 4px solid #4caf50;'>
                <p style='margin: 0; color: #2d3748; font-size: 1rem;'>
                    <strong style='color: #4caf50; font-size: 1.1rem;'>🔒 Security Note:</strong><br/>
                    <span style='color: #4a5568;'>We do not store your payment details. All payments are processed securely through encrypted channels.</span>
                </p>
            </div>

            <!-- Footer -->
            <div style='margin-top: 40px; padding-top: 30px; border-top: 2px solid #e9ecef; text-align: center;'>
                <p style='color: #4a5568; margin: 10px 0; font-size: 1rem;'>
                    Thank you for choosing <strong style='color: #667eea; font-size: 1.1rem;'>FlyService ✈</strong>
                </p>
                <p style='color: #718096; margin: 5px 0; font-size: 0.9rem;'>
                    We're excited to be part of your journey!
                </p>
            </div>
        </div>
    </div>
</body>
</html>"
                };

                message.To.Add(order.User.Email);

                await client.SendMailAsync(message);
                Console.WriteLine($"Payment email sent to {order.User.Email} for Order #{order.Id}");
            }
            catch (Exception ex)
            {
                // אל תשאיר catch ריק – אחרת אתה לא תדע למה זה נכשל
                Console.WriteLine("SMTP ERROR: " + ex);
                // אפשר גם לשים TempData אם תרצה להציג הודעה, אבל לא חובה
                // TempData["Error"] = "Payment succeeded but email could not be sent.";
            }
        }

    
        private async Task SendPaymentConfirmationEmail(Order order)
        {
            if (string.IsNullOrEmpty(order.User?.Email)) return;

            var smtp = _configuration.GetSection("Smtp");

            var client = new SmtpClient(smtp["Host"], int.Parse(smtp["Port"]))
            {
                Credentials = new System.Net.NetworkCredential(smtp["Email"], smtp["Password"]),
                EnableSsl = true
            };



            var message = new MailMessage
            {
                From = new MailAddress(smtp["Email"], "FlyService"),
                Subject = "Payment Successful ✈",
                IsBodyHtml = true,
                Body = $@"
                <h2>Payment Successful</h2>
                <p>Order ID: {order.Id}</p>
                <p>Total Paid: ${order.TotalAmount}</p>
                <p>Date: {order.PaymentDate}</p>
                <h3>Trips Details:</h3>
                <ul>
                {string.Join("", order.OrderItems.Select(oi => $"<li>{oi.TravelPackage.Destination} - {oi.NumberOfRooms} Room(s) - ${oi.Price}</li>"))}
                </ul>
                <p>Thank you for choosing <b>FlyService ✈</b></p>"
            };

            message.To.Add(order.User.Email);
            await client.SendMailAsync(message);
        }

        private async Task SendWaitingListJoinEmail(int userId, TravelPackage package, int position)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null || string.IsNullOrEmpty(user.Email)) return;

            try
            {
                var smtp = _configuration.GetSection("Smtp");
                var pass = smtp["Password"]?.Replace(" ", "");
                var host = smtp["Host"];
                var portStr = smtp["Port"];
                var fromEmail = smtp["Email"];

                if (string.IsNullOrWhiteSpace(host) ||
                    string.IsNullOrWhiteSpace(portStr) ||
                    string.IsNullOrWhiteSpace(fromEmail) ||
                    string.IsNullOrWhiteSpace(pass) ||
                    !int.TryParse(portStr, out int port))
                {
                    return;
                }

                using var client = new SmtpClient(host, port)
                {
                    EnableSsl = true,
                    UseDefaultCredentials = false,
                    Credentials = new System.Net.NetworkCredential(fromEmail, pass),
                    DeliveryMethod = SmtpDeliveryMethod.Network,
                    Timeout = 15000
                };

                using var message = new MailMessage
                {
                    From = new MailAddress(fromEmail, "FlyService ✈"),
                    Subject = $"⏳ You've been added to the waiting list - {package.Destination}",
                    IsBodyHtml = true,
                    Body = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin: 0; padding: 0; font-family: -apple-system, BlinkMacSystemFont, ''Segoe UI'', Roboto, ''Helvetica Neue'', Arial, sans-serif; background-color: #f5f7fa;'>
    <div style='max-width: 650px; margin: 0 auto; background-color: #ffffff;'>
        <!-- Header -->
        <div style='background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); padding: 40px 30px; text-align: center;'>
            <h1 style='color: white; margin: 0; font-size: 2.2rem; font-weight: 700;'>
                ⏳ Waiting List
            </h1>
            <p style='color: rgba(255,255,255,0.9); margin: 15px 0 0 0; font-size: 1.2rem; font-weight: 600;'>
                You've been added to the queue
            </p>
        </div>

        <!-- Content -->
        <div style='padding: 40px 30px;'>
            <!-- Greeting -->
            <div style='margin-bottom: 30px;'>
                <p style='color: #4a5568; font-size: 1.1rem; line-height: 1.6; margin: 0;'>
                    Hello <strong style='color: #2d3748;'>{user.Username}</strong>,
                </p>
                <p style='color: #4a5568; font-size: 1.1rem; line-height: 1.6; margin: 15px 0 0 0;'>
                    We've added you to the waiting list for <strong style='color: #667eea;'>{package.Destination}</strong>.
                </p>
            </div>

            <!-- Package Information -->
            <div style='background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); padding: 25px; border-radius: 15px; margin-bottom: 20px; color: white;'>
                <h3 style='margin: 0 0 20px 0; color: white; font-size: 1.5rem; font-weight: 700;'>
                    ✈️ {package.Destination}
                </h3>
                <div style='background: rgba(255,255,255,0.25); padding: 18px; border-radius: 10px;'>
                    <div style='margin-bottom: 12px;'>
                        <strong>📍 Location:</strong> {package.Destination}, {package.Country}
                    </div>
                    <div style='margin-bottom: 12px;'>
                        <strong>📅 Departure:</strong> {package.StartDate:MMMM dd, yyyy}
                    </div>
                    <div style='margin-bottom: 12px;'>
                        <strong>📅 Return:</strong> {package.EndDate:MMMM dd, yyyy}
                    </div>
                    <div style='margin-top: 15px; padding-top: 15px; border-top: 1px solid rgba(255,255,255,0.3);'>
                        <strong style='font-size: 1.1rem;'>Your Position in Queue: #{position}</strong>
                    </div>
                </div>
            </div>

            <!-- Important Information -->
            <div style='background: linear-gradient(135deg, #fff8e1 0%, #ffe082 100%); padding: 25px; border-radius: 12px; margin-top: 30px; border-left: 4px solid #ffc107;'>
                <h3 style='color: #2d3748; margin-top: 0;'>
                    <i class='bi bi-info-circle' style='margin-right: 8px; color: #ffc107;'></i>
                    What happens next?
                </h3>
                <ul style='color: #4a5568; line-height: 1.8; margin: 10px 0; padding-left: 20px;'>
                    <li>We'll notify you immediately when rooms become available</li>
                    <li>You'll have 24 hours to complete your purchase</li>
                    <li>If you don't purchase within 24 hours, the offer will go to the next person in line</li>
                    <li>You can check your position in the queue anytime from your cart</li>
                </ul>
            </div>

            <!-- Footer -->
            <div style='margin-top: 40px; padding-top: 30px; border-top: 2px solid #e9ecef; text-align: center;'>
                <p style='color: #4a5568; margin: 10px 0; font-size: 1rem;'>
                    We'll keep you updated!
                </p>
                <p style='color: #718096; margin: 5px 0; font-size: 0.9rem;'>
                    Safe travels from <strong style='color: #667eea; font-size: 1.1rem;'>FlyService ✈</strong>
                </p>
            </div>
        </div>
    </div>
</body>
</html>"
                };

                message.To.Add(user.Email);
                await client.SendMailAsync(message);
            }
            catch (Exception ex)
            {
                // Log error but don't fail the operation
                Console.WriteLine($"Error sending waiting list email: {ex.Message}");
            }
        }

        private async Task ProcessWaitingListForPackage(TravelPackage package)
        {
            var waitingEntries = await _context.WaitingListEntries
                .Include(w => w.User)
                .Where(w => w.TravelPackageId == package.Id &&
                           w.IsActive &&
                           !w.IsNotified)
                .OrderBy(w => w.JoinedAt)
                .ToListAsync();

            int availableRooms = package.AvailableRooms;

            foreach (var entry in waitingEntries)
            {
                if (availableRooms <= 0) break;

                int roomsToOffer = Math.Min(entry.RequestedRooms, availableRooms);

                if (roomsToOffer > 0)
                {
                    // Mark as notified
                    entry.IsNotified = true;
                    entry.NotifiedAt = DateTime.Now;
                    entry.ExpiresAt = DateTime.Now.AddHours(24);
                    entry.OfferedRooms = roomsToOffer;
                    entry.RoomReserved = true;
                    entry.ReservedAt = DateTime.Now;

                    // Update or create cart item
                    var cartItem = await _context.CartItems
                        .FirstOrDefaultAsync(c => c.UserId == entry.UserId &&
                                                 c.TravelPackageId == package.Id);

                    if (cartItem == null)
                    {
                        cartItem = new CartItem
                        {
                            UserId = entry.UserId,
                            TravelPackageId = package.Id,
                            NumberOfRooms = roomsToOffer,
                            ExtraRooms = 0,
                            NumberOfPeople = roomsToOffer * 2,
                            Price = package.Price,
                            Quantity = 1,
                            IsWaitingListItem = true,
                            WaitingListEntryId = entry.Id,
                            WaitingListPosition = entry.PositionInQueue,
                            AvailableForPurchase = true,
                            PurchaseDeadline = DateTime.Now.AddHours(24)
                        };
                        await _context.CartItems.AddAsync(cartItem);
                    }
                    else
                    {
                        cartItem.IsWaitingListItem = true;
                        cartItem.WaitingListEntryId = entry.Id;
                        cartItem.WaitingListPosition = entry.PositionInQueue;
                        cartItem.NumberOfRooms = roomsToOffer;
                        cartItem.NumberOfPeople = roomsToOffer * 2;
                        cartItem.AvailableForPurchase = true;
                        cartItem.PurchaseDeadline = DateTime.Now.AddHours(24);
                        _context.CartItems.Update(cartItem);
                    }

                    // Reserve rooms
                    package.AvailableRooms -= roomsToOffer;
                    availableRooms -= roomsToOffer;

                    await _context.SaveChangesAsync();

                    // Send email notification
                    await SendRoomAvailableEmailForEntry(entry, package, roomsToOffer);
                }
            }
        }

        private async Task SendRoomAvailableEmailForEntry(WaitingListEntry entry, TravelPackage package, int roomsOffered)
        {
            var user = await _context.Users.FindAsync(entry.UserId);
            if (user == null || string.IsNullOrEmpty(user.Email)) return;

            try
            {
                var smtp = _configuration.GetSection("Smtp");
                var pass = smtp["Password"]?.Replace(" ", "");
                var host = smtp["Host"];
                var portStr = smtp["Port"];
                var fromEmail = smtp["Email"];

                if (string.IsNullOrWhiteSpace(host) ||
                    string.IsNullOrWhiteSpace(portStr) ||
                    string.IsNullOrWhiteSpace(fromEmail) ||
                    string.IsNullOrWhiteSpace(pass) ||
                    !int.TryParse(portStr, out int port))
                {
                    return;
                }

                using var client = new SmtpClient(host, port)
                {
                    EnableSsl = true,
                    UseDefaultCredentials = false,
                    Credentials = new System.Net.NetworkCredential(fromEmail, pass),
                    DeliveryMethod = SmtpDeliveryMethod.Network,
                    Timeout = 15000
                };

                using var message = new MailMessage
                {
                    From = new MailAddress(fromEmail, "FlyService ✈"),
                    Subject = $"🎉 Rooms Available! - {package.Destination}",
                    IsBodyHtml = true,
                    Body = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin: 0; padding: 0; font-family: -apple-system, BlinkMacSystemFont, ''Segoe UI'', Roboto, ''Helvetica Neue'', Arial, sans-serif; background-color: #f5f7fa;'>
    <div style='max-width: 650px; margin: 0 auto; background-color: #ffffff;'>
        <!-- Header -->
        <div style='background: linear-gradient(135deg, #10b981 0%, #059669 100%); padding: 40px 30px; text-align: center;'>
            <h1 style='color: white; margin: 0; font-size: 2.2rem; font-weight: 700;'>
                🎉 Great News!
            </h1>
            <p style='color: rgba(255,255,255,0.9); margin: 15px 0 0 0; font-size: 1.2rem; font-weight: 600;'>
                Rooms are now available!
            </p>
        </div>

        <!-- Content -->
        <div style='padding: 40px 30px;'>
            <!-- Greeting -->
            <div style='margin-bottom: 30px;'>
                <p style='color: #4a5568; font-size: 1.1rem; line-height: 1.6; margin: 0;'>
                    Hello <strong style='color: #2d3748;'>{user.Username}</strong>,
                </p>
                <p style='color: #4a5568; font-size: 1.1rem; line-height: 1.6; margin: 15px 0 0 0;'>
                    Good news! Rooms are now available for <strong style='color: #10b981;'>{package.Destination}</strong>!
                </p>
            </div>

            <!-- Package Information -->
            <div style='background: linear-gradient(135deg, #10b981 0%, #059669 100%); padding: 25px; border-radius: 15px; margin-bottom: 20px; color: white;'>
                <h3 style='margin: 0 0 20px 0; color: white; font-size: 1.5rem; font-weight: 700;'>
                    ✈️ {package.Destination}
                </h3>
                <div style='background: rgba(255,255,255,0.25); padding: 18px; border-radius: 10px;'>
                    <div style='margin-bottom: 12px;'>
                        <strong>📍 Location:</strong> {package.Destination}, {package.Country}
                    </div>
                    <div style='margin-bottom: 12px;'>
                        <strong>📅 Departure:</strong> {package.StartDate:MMMM dd, yyyy}
                    </div>
                    <div style='margin-bottom: 12px;'>
                        <strong>📅 Return:</strong> {package.EndDate:MMMM dd, yyyy}
                    </div>
                    <div style='margin-top: 15px; padding-top: 15px; border-top: 1px solid rgba(255,255,255,0.3);'>
                        <strong style='font-size: 1.1rem;'>Rooms Available: {roomsOffered}</strong>
                    </div>
                </div>
            </div>

            <!-- Urgent Action -->
            <div style='background: linear-gradient(135deg, #fef3c7 0%, #fde68a 100%); padding: 25px; border-radius: 12px; margin-top: 30px; border-left: 4px solid #f59e0b;'>
                <h3 style='color: #2d3748; margin-top: 0;'>
                    ⏰ Action Required
                </h3>
                <p style='color: #4a5568; line-height: 1.8; margin: 10px 0;'>
                    <strong>You have 24 hours</strong> to complete your purchase. After that, the rooms will be offered to the next person in the waiting list.
                </p>
                <p style='color: #4a5568; line-height: 1.8; margin: 10px 0 0 0;'>
                    Please visit your cart to complete the booking.
                </p>
            </div>

            <!-- Footer -->
            <div style='margin-top: 40px; padding-top: 30px; border-top: 2px solid #e9ecef; text-align: center;'>
                <p style='color: #4a5568; margin: 10px 0; font-size: 1rem;'>
                    Don't miss out on this opportunity!
                </p>
                <p style='color: #718096; margin: 5px 0; font-size: 0.9rem;'>
                    Safe travels from <strong style='color: #10b981; font-size: 1.1rem;'>FlyService ✈</strong>
                </p>
            </div>
        </div>
    </div>
</body>
</html>"
                };

                message.To.Add(user.Email);
                await client.SendMailAsync(message);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error sending room available email: {ex.Message}");
            }
        }

        [HttpGet]
        public async Task<IActionResult> WaitingListDecision(int id, string action, int? rooms)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var waitingEntry = await _context.WaitingListEntries
                .Include(w => w.TravelPackage)
                .Include(w => w.User)
                .FirstOrDefaultAsync(w => w.Id == id && w.UserId == userId && w.IsActive && w.IsNotified);

            if (waitingEntry == null)
            {
                TempData["Error"] = "Waiting list entry not found or expired.";
                return RedirectToAction("Cart");
            }

            if (waitingEntry.ExpiresAt < DateTime.Now)
            {
                TempData["Error"] = "This offer has expired.";

                // Release reserved rooms
                if (waitingEntry.RoomReserved && waitingEntry.OfferedRooms.HasValue)
                {
                    waitingEntry.TravelPackage.AvailableRooms += waitingEntry.OfferedRooms.Value;
                    waitingEntry.RoomReserved = false;
                }

                waitingEntry.IsActive = false;
                waitingEntry.IsNotified = false;
                await _context.SaveChangesAsync();

                return RedirectToAction("Cart");
            }

            if (action == "accept" && rooms.HasValue)
            {
                // User accepts the offered rooms
                if (rooms.Value > 0 && rooms.Value <= waitingEntry.OfferedRooms)
                {
                    // Update cart item
                    var cartItem = await _context.CartItems
                        .FirstOrDefaultAsync(c => c.WaitingListEntryId == id && c.UserId == userId);

                    if (cartItem != null)
                    {
                        cartItem.NumberOfRooms = rooms.Value;
                        cartItem.NumberOfPeople = rooms.Value * 2;
                        cartItem.AvailableForPurchase = true;
                        cartItem.PurchaseDeadline = DateTime.Now.AddHours(24);
                        cartItem.OriginalRequestedRooms = waitingEntry.RequestedRooms;
                        cartItem.OfferedRooms = rooms.Value;
                        _context.CartItems.Update(cartItem);
                    }

                    // Mark waiting list entry
                    waitingEntry.IsActive = false;
                    waitingEntry.OfferAccepted = true;
                    waitingEntry.CancelledAt = DateTime.Now;
                    // Rooms stay reserved (already reduced in ProcessWaitingList)

                    await _context.SaveChangesAsync();

                    TempData["Success"] = $"You've accepted {rooms.Value} room(s). The item is now in your cart for checkout.";
                    return RedirectToAction("Cart");
                }
            }
            else if (action == "wait")
            {
                // User wants to wait for full request
                // Release the reserved rooms
                if (waitingEntry.RoomReserved && waitingEntry.OfferedRooms.HasValue)
                {
                    waitingEntry.TravelPackage.AvailableRooms += waitingEntry.OfferedRooms.Value;
                    waitingEntry.RoomReserved = false;
                }

                // Keep them on waiting list but remove notification
                waitingEntry.IsNotified = false;
                waitingEntry.ExpiresAt = null;
                waitingEntry.OfferedRooms = null;
                waitingEntry.IsPartialOffer = false;

                // Update cart item to show it's still waiting
                var cartItem = await _context.CartItems
                    .FirstOrDefaultAsync(c => c.WaitingListEntryId == id);

                if (cartItem != null)
                {
                    cartItem.AvailableForPurchase = false;
                    cartItem.PurchaseDeadline = null;
                    cartItem.NumberOfRooms = waitingEntry.RequestedRooms; // Reset to original request
                    cartItem.NumberOfPeople = waitingEntry.RequestedRooms * 2;
                    cartItem.OfferedRooms = null;
                    _context.CartItems.Update(cartItem);
                }

                await _context.SaveChangesAsync();

                TempData["Info"] = "You've chosen to wait for your full room request. We'll notify you when available.";
                return RedirectToAction("Cart");
            }
            else if (action == "decline")
            {
                // User declines the offer
                // Release reserved rooms
                if (waitingEntry.RoomReserved && waitingEntry.OfferedRooms.HasValue)
                {
                    waitingEntry.TravelPackage.AvailableRooms += waitingEntry.OfferedRooms.Value;
                    waitingEntry.RoomReserved = false;
                }

                waitingEntry.IsActive = false;
                waitingEntry.CancelledAt = DateTime.Now;

                // Remove cart item
                var cartItem = await _context.CartItems
                    .FirstOrDefaultAsync(c => c.WaitingListEntryId == id);

                if (cartItem != null)
                {
                    _context.CartItems.Remove(cartItem);
                }

                await _context.SaveChangesAsync();

                TempData["Info"] = "You've declined the waiting list offer.";
                return RedirectToAction("Cart");
            }

            // Show decision page with partial offer info
            ViewBag.IsPartialOffer = waitingEntry.IsPartialOffer;
            ViewBag.OfferedRooms = waitingEntry.OfferedRooms;
            ViewBag.RequestedRooms = waitingEntry.RequestedRooms;

            return View(waitingEntry);
        }
        private async Task SendWaitingListEmail(string toEmail, TravelPackage package, DateTime expiresAt)
        {
            var smtp = _configuration.GetSection("Smtp");
            var client = new SmtpClient(smtp["Host"], int.Parse(smtp["Port"]))
            {
                Credentials = new System.Net.NetworkCredential(smtp["Email"], smtp["Password"]),
                EnableSsl = true
            };

            var message = new MailMessage
            {
                From = new MailAddress(smtp["Email"], "FlyService"),
                Subject = $"Waiting List for {package.Destination}",
                IsBodyHtml = true,
                Body = $"You are on the waiting list for {package.Destination}. Expires at {expiresAt}."
            };
            message.To.Add(toEmail);
            await client.SendMailAsync(message);
        }
        public async Task<IActionResult> MyTrips()
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var now = DateTime.Now;

            var orders = await _context.Orders
                .Include(o => o.OrderItems)
                .ThenInclude(oi => oi.TravelPackage)
                .Where(o => o.UserId == userId && o.IsPaid)
                .ToListAsync();

            var allTrips = orders
                .SelectMany(o => o.OrderItems)
                .Where(oi => oi.TravelPackage != null)
                .Select(oi =>
                {
                    var p = oi.TravelPackage;
                    var cancelDeadline = (p.CancellationDeadline ?? p.StartDate.AddDays(-1));
                    var canCancel = !oi.IsCancelled && now < p.StartDate && now <= cancelDeadline;
                    var isPast = p.EndDate <= now;
                    var timeSpan = isPast ? (now - p.EndDate) : (p.StartDate - now);

                    return new UpcomingTripViewModel
                    {
                        OrderItemId = oi.Id,
                        PackageId = p.Id,
                        Destination = p.Destination,
                        Country = p.Country,
                        Description = p.TripDescription,
                        ImagePath = p.ImagePath ?? "/images/default-package.jpg", // Add image path
                        DepartureDate = p.StartDate,
                        EndDate = p.EndDate,
                        CancellationDeadline = cancelDeadline,
                        CanCancel = canCancel,
                        RemainingTime = timeSpan,
                        IsPast = isPast,
                        IsCancelled = oi.IsCancelled
                    };
                })
                .ToList();

            // Split into upcoming and past
            ViewBag.UpcomingTrips = allTrips.Where(t => !t.IsPast).OrderBy(t => t.DepartureDate).ToList();
            ViewBag.PastTrips = allTrips.Where(t => t.IsPast).OrderByDescending(t => t.EndDate).ToList();

            return View(allTrips);
        }


        [HttpGet]
        public async Task<IActionResult> DownloadItinerary(int packageId)
        {
            var travelPackage = await _context.TravelPackages
                .FirstOrDefaultAsync(p => p.Id == packageId);

            if (travelPackage == null)
            {
                TempData["Error"] = "Package not found.";
                return RedirectToAction("Shop");
            }

            using var ms = new MemoryStream();

            // iText 7 classes
            PdfWriter writer = new PdfWriter(ms);
            PdfDocument pdf = new PdfDocument(writer);
            Document document = new Document(pdf);

            // Colors
            var primaryColor = new iText.Kernel.Colors.DeviceRgb(102, 126, 234); // #667eea
            var secondaryColor = new iText.Kernel.Colors.DeviceRgb(118, 75, 162); // #764ba2
            var lightGray = new iText.Kernel.Colors.DeviceRgb(248, 249, 250);
            var darkGray = new iText.Kernel.Colors.DeviceRgb(108, 117, 125);
            var textColor = new iText.Kernel.Colors.DeviceRgb(33, 37, 41);

            // Header with gradient effect (simulated with colored background)
            var headerTable = new Table(1).UseAllAvailableWidth();
            headerTable.SetBackgroundColor(primaryColor);
            headerTable.SetPadding(20);
            
            var headerCell = new Cell()
                .Add(new Paragraph("✈ TRAVEL ITINERARY")
                    .SetFontSize(28)
                    .SetBold()
                    .SetFontColor(iText.Kernel.Colors.ColorConstants.WHITE)
                    .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER))
                .SetBorder(iText.Layout.Borders.Border.NO_BORDER)
                .SetPaddingBottom(10);
            
            headerTable.AddCell(headerCell);
            document.Add(headerTable);

            // Spacing
            document.Add(new Paragraph().SetMarginBottom(20));

            // Package Title
            var titleParagraph = new Paragraph(travelPackage.Destination)
                .SetFontSize(24)
                .SetBold()
                .SetFontColor(textColor)
                .SetMarginBottom(5)
                .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER);
            document.Add(titleParagraph);

            var subtitleParagraph = new Paragraph($"📍 {travelPackage.Country}")
                .SetFontSize(14)
                .SetFontColor(darkGray)
                .SetMarginBottom(30)
                .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER);
            document.Add(subtitleParagraph);

            // Package Info Section - Enhanced
            var infoTitle = new Paragraph("📋 Package Information")
                .SetFontSize(20)
                .SetBold()
                .SetFontColor(primaryColor)
                .SetMarginBottom(20)
                .SetMarginTop(10);
            document.Add(infoTitle);

            // Details Table - 2 columns
            var detailsTable = new Table(2).UseAllAvailableWidth();
            detailsTable.SetMarginBottom(30);

            // Helper function to create info cells
            Func<string, string, Cell> createInfoCell = (label, value) => new Cell()
                .Add(new Paragraph(label)
                    .SetFontSize(9)
                    .SetFontColor(darkGray)
                    .SetMarginBottom(3))
                .Add(new Paragraph(value)
                    .SetFontSize(13)
                    .SetBold()
                    .SetFontColor(textColor))
                .SetBackgroundColor(lightGray)
                .SetPadding(18)
                .SetBorder(iText.Layout.Borders.Border.NO_BORDER);

            // Row 1: Package Type & Price
            detailsTable.AddCell(createInfoCell("Package Type", travelPackage.Type.ToString()));
            detailsTable.AddCell(createInfoCell("Base Price", $"${travelPackage.Price:N2}"));

            // Row 2: Start Date & End Date
            detailsTable.AddCell(createInfoCell("Departure Date", travelPackage.StartDate.ToString("dddd, MMMM dd, yyyy")));
            detailsTable.AddCell(createInfoCell("Return Date", travelPackage.EndDate.ToString("dddd, MMMM dd, yyyy")));

            // Calculate trip duration
            var tripDuration = (travelPackage.EndDate - travelPackage.StartDate).Days;
            
            // Row 3: Trip Duration & Booking Deadline
            detailsTable.AddCell(createInfoCell("Trip Duration", $"{tripDuration} {(tripDuration == 1 ? "Day" : "Days")}"));
            detailsTable.AddCell(createInfoCell("Last Booking Date", travelPackage.BookingDeadline.ToString("MMMM dd, yyyy")));

            // Row 4: Available Rooms & Extra Room Price
            detailsTable.AddCell(createInfoCell("Available Rooms", travelPackage.AvailableRooms.ToString()));
            detailsTable.AddCell(createInfoCell("Extra Room Price", $"${travelPackage.ExtraRoomPrice:N2}"));

            // Row 5: Room Capacity & Age Limit (if exists)
            detailsTable.AddCell(createInfoCell("Room Capacity", $"{travelPackage.RoomCapacity} {(travelPackage.RoomCapacity == 1 ? "Person" : "People")} per room"));
            var ageLimitText = travelPackage.AgeLimit.HasValue ? $"Minimum {travelPackage.AgeLimit} years" : "No age limit";
            detailsTable.AddCell(createInfoCell("Age Limit", ageLimitText));

            document.Add(detailsTable);

            // Trip Description Section - Enhanced
            var itineraryTitle = new Paragraph("📝 Trip Description")
                .SetFontSize(20)
                .SetBold()
                .SetFontColor(primaryColor)
                .SetMarginTop(25)
                .SetMarginBottom(15);
            document.Add(itineraryTitle);

            var itineraryBox = new Table(1).UseAllAvailableWidth();
            var descriptionText = string.IsNullOrWhiteSpace(travelPackage.TripDescription) 
                ? "No description provided for this trip." 
                : travelPackage.TripDescription;
            
            var itineraryCell = new Cell()
                .Add(new Paragraph(descriptionText)
                    .SetFontSize(11)
                    .SetFontColor(textColor))
                .SetBackgroundColor(lightGray)
                .SetPadding(25)
                .SetBorder(iText.Layout.Borders.Border.NO_BORDER);
            itineraryBox.AddCell(itineraryCell);
            document.Add(itineraryBox);

            // Additional Information Section
            var additionalTitle = new Paragraph("ℹ️ Additional Information")
                .SetFontSize(20)
                .SetBold()
                .SetFontColor(primaryColor)
                .SetMarginTop(25)
                .SetMarginBottom(15);
            document.Add(additionalTitle);

            var additionalTable = new Table(1).UseAllAvailableWidth();
            var additionalInfo = new System.Text.StringBuilder();
            additionalInfo.AppendLine($"• Package Status: {(travelPackage.IsActive ? "Active" : "Inactive")}");
            additionalInfo.AppendLine($"• Booking Deadline: {travelPackage.BookingDeadline:MMMM dd, yyyy}");
            if (travelPackage.CancellationDeadline.HasValue)
            {
                additionalInfo.AppendLine($"• Cancellation Deadline: {travelPackage.CancellationDeadline.Value:MMMM dd, yyyy}");
            }
            additionalInfo.AppendLine($"• Document Generated: {DateTime.Now:MMMM dd, yyyy 'at' HH:mm}");

            var additionalCell = new Cell()
                .Add(new Paragraph(additionalInfo.ToString())
                    .SetFontSize(10)
                    .SetFontColor(darkGray))
                .SetBackgroundColor(new iText.Kernel.Colors.DeviceRgb(250, 250, 250))
                .SetPadding(20)
                .SetBorder(iText.Layout.Borders.Border.NO_BORDER);
            additionalTable.AddCell(additionalCell);
            document.Add(additionalTable);

            // Contact Information Section
            var contactTitle = new Paragraph("📞 Contact & Support")
                .SetFontSize(18)
                .SetBold()
                .SetFontColor(primaryColor)
                .SetMarginTop(25)
                .SetMarginBottom(15);
            document.Add(contactTitle);

            var contactBox = new Table(1).UseAllAvailableWidth();
            var contactCell = new Cell()
                .Add(new Paragraph("For any questions or assistance regarding your trip, please contact our support team.")
                    .SetFontSize(10)
                    .SetFontColor(textColor))
                .SetBackgroundColor(new iText.Kernel.Colors.DeviceRgb(240, 248, 255))
                .SetPadding(20)
                .SetBorder(iText.Layout.Borders.Border.NO_BORDER);
            contactBox.AddCell(contactCell);
            document.Add(contactBox);

            // Footer
            document.Add(new Paragraph().SetMarginBottom(30));

            var footerTable = new Table(1).UseAllAvailableWidth();
            footerTable.SetBackgroundColor(primaryColor);
            footerTable.SetPadding(20);

            var footerCell = new Cell()
                .Add(new Paragraph("✈️ FlyService")
                    .SetFontSize(16)
                    .SetBold()
                    .SetFontColor(iText.Kernel.Colors.ColorConstants.WHITE)
                    .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER)
                    .SetMarginBottom(5))
                .Add(new Paragraph("Thank you for choosing FlyService!")
                    .SetFontSize(12)
                    .SetFontColor(iText.Kernel.Colors.ColorConstants.WHITE)
                    .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER)
                    .SetMarginBottom(3))
                .Add(new Paragraph($"Document generated on {DateTime.Now:MMMM dd, yyyy 'at' HH:mm}")
                    .SetFontSize(9)
                    .SetFontColor(new iText.Kernel.Colors.DeviceRgb(220, 220, 220))
                    .SetTextAlignment(iText.Layout.Properties.TextAlignment.CENTER))
                .SetBorder(iText.Layout.Borders.Border.NO_BORDER);
            
            footerTable.AddCell(footerCell);
            document.Add(footerTable);

            document.Close();

            string fileName = $"Itinerary_{travelPackage.Destination.Replace(" ", "_")}_{DateTime.Now:yyyyMMdd}.pdf";
            return File(ms.ToArray(), "application/pdf", fileName);
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> QuickAddToCart(int id)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null) return RedirectToAction("Login", "Auth");

            var now = DateTime.Now;

            var package = await _context.TravelPackages
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Id == id && p.IsActive);

            if (package == null)
            {
                TempData["Error"] = "Package not found.";
                return RedirectToAction("Shop");
            }

            // Original logic: Just add to cart without checking rooms
            // Room availability will be checked during checkout/payment
            var activeDiscount = package.Discounts?
                .OrderByDescending(d => d.CreatedDate)
                .FirstOrDefault(d => d.StartDate <= now && d.EndDate >= now);

            var priceToUse = activeDiscount?.NewPrice ?? package.Price;

            var existingItem = await _context.CartItems
                .FirstOrDefaultAsync(c => c.UserId == userId && c.TravelPackageId == id && !c.IsWaitingListItem);

            if (existingItem != null)
            {
                existingItem.NumberOfRooms += 1;
                existingItem.Quantity += 1;
                _context.CartItems.Update(existingItem);
            }
            else
            {
                _context.CartItems.Add(new CartItem
                {
                    UserId = userId.Value,
                    TravelPackageId = id,
                    NumberOfRooms = 1,
                    ExtraRooms = 0,
                    NumberOfPeople = 1,
                    Price = priceToUse,
                    Quantity = 1
                });
            }

            await _context.SaveChangesAsync();
            TempData["Success"] = "Added to cart.";
            return RedirectToAction("Shop");
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelTrip(int orderItemId)
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
                return RedirectToAction("Login", "Auth");

            var item = await _context.OrderItems
                .Include(oi => oi.Order)
                .Include(oi => oi.TravelPackage)
                .FirstOrDefaultAsync(oi => oi.Id == orderItemId);

            if (item == null || item.Order == null || item.TravelPackage == null)
            {
                TempData["Error"] = "Booking not found.";
                return RedirectToAction("MyTrips");
            }

            if (item.Order.UserId != userId.Value || !item.Order.IsPaid)
            {
                TempData["Error"] = "You are not allowed to cancel this booking.";
                return RedirectToAction("MyTrips");
            }

            if (item.IsCancelled)
            {
                TempData["Error"] = "This booking is already cancelled.";
                return RedirectToAction("MyTrips");
            }

            var package = item.TravelPackage;

            // אם אין דדליין שהוגדר (null) — ברירת מחדל: יום לפני תחילת הטיול
            var cancelDeadline = package.CancellationDeadline ?? package.StartDate.AddDays(-1);

            if (DateTime.Now >= package.StartDate || DateTime.Now > cancelDeadline)
            {
                TempData["Error"] = $"Cancellation is closed for this trip. Last cancellation date: {cancelDeadline:yyyy-MM-dd}.";
                return RedirectToAction("MyTrips");
            }

            item.IsCancelled = true;
            item.CancelledAt = DateTime.Now;

            int roomsToRestore = Math.Max(1, item.NumberOfRooms + item.ExtraRooms);
            package.AvailableRooms += roomsToRestore;

            // Remove user from any existing waiting list entries for this package
            // This allows them to join again or purchase directly after cancellation
            var userWaitingEntries = await _context.WaitingListEntries
                .Where(w => w.UserId == userId.Value && 
                           w.TravelPackageId == package.Id && 
                           w.IsActive)
                .ToListAsync();

            foreach (var waitingEntry in userWaitingEntries)
            {
                // If rooms were reserved, release them
                if (waitingEntry.RoomReserved && waitingEntry.OfferedRooms.HasValue)
                {
                    package.AvailableRooms += waitingEntry.OfferedRooms.Value;
                }

                // Deactivate waiting list entry
                waitingEntry.IsActive = false;
                waitingEntry.CancelledAt = DateTime.Now;
                _context.WaitingListEntries.Update(waitingEntry);

                // Remove associated cart items
                var cartItems = await _context.CartItems
                    .Where(c => c.WaitingListEntryId == waitingEntry.Id && c.UserId == userId.Value)
                    .ToListAsync();
                _context.CartItems.RemoveRange(cartItems);
            }

            await _context.SaveChangesAsync();

            // After cancellation, check if we need to notify next in waiting list
            // Reload package with waiting list to check for pending entries
            var packageWithWaitingList = await _context.TravelPackages
                .Include(p => p.WaitingList)
                .FirstOrDefaultAsync(p => p.Id == package.Id);

            // Recalculate positions after removing user from waiting list
            await RecalculateWaitingListPositions(package.Id);

            if (packageWithWaitingList != null && 
                packageWithWaitingList.WaitingList.Any(w => w.IsActive && !w.IsNotified))
            {
                // Process waiting list for this package - notify next in queue
                await ProcessWaitingListForPackage(packageWithWaitingList);
            }

            await SendCancellationEmail(userId.Value, package, cancelDeadline);

            TempData["Success"] = "Trip cancelled successfully.";
            return RedirectToAction("MyTrips");

        }
        private async Task SendCancellationEmail(int userId, TravelPackage package, DateTime cancelDeadline)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null || string.IsNullOrWhiteSpace(user.Email)) return;

            var smtp = _configuration.GetSection("Smtp");
            var host = smtp["Host"];
            var portStr = smtp["Port"];
            var fromEmail = smtp["Email"];
            var pass = smtp["Password"]?.Replace(" ", ""); // חשוב

            if (string.IsNullOrWhiteSpace(host) ||
                string.IsNullOrWhiteSpace(portStr) ||
                string.IsNullOrWhiteSpace(fromEmail) ||
                string.IsNullOrWhiteSpace(pass) ||
                !int.TryParse(portStr, out int port))
            {
                _logger.LogWarning("SMTP config missing/invalid.");
                return;
            }

            try
            {
                using var client = new SmtpClient(host, port)
                {
                    EnableSsl = true,
                    UseDefaultCredentials = false,
                    Credentials = new System.Net.NetworkCredential(fromEmail, pass),
                    DeliveryMethod = SmtpDeliveryMethod.Network,
                    Timeout = 15000
                };

                using var message = new MailMessage
                {
                    From = new MailAddress(fromEmail, "FlyService ✈"),
                    Subject = $"✅ Trip Cancellation Confirmed - {package.Destination}",
                    IsBodyHtml = true,
                    Body = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin: 0; padding: 0; font-family: -apple-system, BlinkMacSystemFont, ''Segoe UI'', Roboto, ''Helvetica Neue'', Arial, sans-serif; background-color: #f5f7fa;'>
    <div style='max-width: 650px; margin: 0 auto; background-color: #ffffff;'>
        <!-- Header -->
        <div style='background: linear-gradient(135deg, #f44336 0%, #c62828 100%); padding: 40px 30px; text-align: center;'>
            <h1 style='color: white; margin: 0; font-size: 2rem; font-weight: 700;'>
                ✅ Cancellation Confirmed
            </h1>
            <p style='color: rgba(255,255,255,0.9); margin: 10px 0 0 0; font-size: 1.1rem;'>Your trip cancellation has been processed</p>
        </div>

        <!-- Content -->
        <div style='padding: 40px 30px;'>
            <!-- Confirmation Message -->
            <div style='margin-bottom: 30px;'>
                <p style='color: #4a5568; font-size: 1.1rem; line-height: 1.6; margin: 0;'>
                    Hello <strong style='color: #2d3748;'>{user.Username}</strong>,
                </p>
                <p style='color: #4a5568; font-size: 1.1rem; line-height: 1.6; margin: 15px 0 0 0;'>
                    We have successfully processed the cancellation of your trip to <strong style='color: #2d3748;'>{package.Destination}</strong>.
                </p>
            </div>

            <!-- Trip Details -->
            <div style='background: linear-gradient(135deg, #ffebee 0%, #ffcdd2 100%); padding: 25px; border-radius: 12px; margin-bottom: 30px; border-left: 4px solid #f44336;'>
                <h2 style='color: #2d3748; margin-top: 0; margin-bottom: 20px; font-size: 1.5rem;'>
                    <i class='bi bi-info-circle' style='margin-right: 8px; color: #f44336;'></i>
                    Cancelled Trip Details
                </h2>
                <div style='display: grid; gap: 12px;'>
                    <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>📍 Destination:</strong> {package.Destination}</p>
                    <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>🌍 Country:</strong> {package.Country}</p>
                    <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>📅 Original Start Date:</strong> {package.StartDate:MMMM dd, yyyy}</p>
                    <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>📅 Original End Date:</strong> {package.EndDate:MMMM dd, yyyy}</p>
                    <p style='margin: 8px 0; color: #4a5568;'><strong style='color: #2d3748;'>⏰ Cancellation Date:</strong> {DateTime.Now:MMMM dd, yyyy 'at' HH:mm}</p>
                </div>
            </div>

            <!-- Refund Information -->
            <div style='background: linear-gradient(135deg, #e3f2fd 0%, #bbdefb 100%); padding: 20px; border-radius: 12px; margin-top: 30px; border-left: 4px solid #2196f3;'>
                <h3 style='color: #2d3748; margin-top: 0;'>
                    <i class='bi bi-credit-card' style='margin-right: 8px; color: #2196f3;'></i>
                    Refund Information
                </h3>
                <p style='margin: 10px 0; color: #4a5568; line-height: 1.6;'>
                    Your refund will be processed according to our cancellation policy. Please allow 5-10 business days for the refund to appear in your account.
                </p>
            </div>

            <!-- Support -->
            <div style='background: #f5f5f5; padding: 20px; border-radius: 12px; margin-top: 30px; border-left: 4px solid #9e9e9e;'>
                <p style='margin: 0; color: #2d3748; font-size: 1rem;'>
                    <strong>Need Assistance?</strong> If you have any questions about your cancellation or refund, please don't hesitate to contact our support team.
                </p>
            </div>

            <!-- Footer -->
            <div style='margin-top: 40px; padding-top: 30px; border-top: 2px solid #e9ecef; text-align: center;'>
                <p style='color: #4a5568; margin: 10px 0; font-size: 1rem;'>
                    We're sorry to see you go, but we hope to serve you again in the future!
                </p>
                <p style='color: #718096; margin: 5px 0; font-size: 0.9rem;'>
                    Best regards, <strong style='color: #667eea; font-size: 1.1rem;'>FlyService ✈</strong>
                </p>
            </div>
        </div>
    </div>
</body>
</html>"
                };

                message.To.Add(user.Email);
                await client.SendMailAsync(message);
            }
            catch (Exception ex)
            {
                // הכי חשוב: לא להפיל את הפעולה
                _logger.LogError(ex, "Failed to send cancellation email.");
            }
        }

        // GET: /Trips/WaitingListDisplay - Admin view of waiting list
        public async Task<IActionResult> WaitingListDisplay()
        {
            // Check if admin is logged in
            var adminLogged = HttpContext.Session.GetString("AdminLogged");
            if (string.IsNullOrEmpty(adminLogged))
            {
                return RedirectToAction("Login", "Admin");
            }

            var waitingListEntries = await _context.WaitingListEntries
                .Include(w => w.User)
                .Include(w => w.TravelPackage)
                .OrderBy(w => w.TravelPackageId)
                .ThenBy(w => w.PositionInQueue)
                .ToListAsync();

            return View(waitingListEntries);
        }

    }
}