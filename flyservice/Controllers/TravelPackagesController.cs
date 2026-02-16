using flyservice.Data;
using flyservice.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace flyservice.Controllers
{
    public class TravelPackagesController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;

        public TravelPackagesController(ApplicationDbContext context, IConfiguration configuration)
        {
            _context = context;
            _configuration = configuration;
        }
        [HttpGet]
        public async Task<IActionResult> Edit(int? id)
        {
            if (id == null)
            {
                return NotFound();
            }

            var travelPackage = await _context.TravelPackages.FindAsync(id);
            if (travelPackage == null)
            {
                return NotFound();
            }

            return View(travelPackage);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, TravelPackage package, IFormFile ImageFile)
        {
            if (id != package.Id)
                return NotFound();

            var today = DateTime.Now.Date;

            // Validate dates are not in the past
            if (package.StartDate.Date < today)
            {
                ModelState.AddModelError("StartDate", "⚠️ Start date cannot be in the past. Please select a future date.");
            }

            if (package.EndDate.Date < today)
            {
                ModelState.AddModelError("EndDate", "⚠️ End date cannot be in the past. Please select a future date.");
            }

            if (package.BookingDeadline.Date < today)
            {
                ModelState.AddModelError("BookingDeadline", "⚠️ Booking deadline cannot be in the past. Please select a future date.");
            }

            // Validate date ranges
            if (package.EndDate <= package.StartDate)
            {
                ModelState.AddModelError("EndDate", "⚠️ End date must be after start date.");
            }

            if (package.BookingDeadline >= package.StartDate)
            {
                ModelState.AddModelError("BookingDeadline", "⚠️ Booking deadline must be before the trip start date.");
            }

            // Cancellation deadline validation
            if (!package.CancellationDeadline.HasValue)
            {
                package.CancellationDeadline = package.StartDate.AddDays(-1);
                ModelState.Remove(nameof(package.CancellationDeadline));
            }
            else if (package.CancellationDeadline.Value > package.StartDate)
            {
                ModelState.AddModelError("CancellationDeadline", "⚠️ Cancellation deadline must be on or before the trip start date.");
            }

            // Validate price
            if (package.Price <= 0)
            {
                ModelState.AddModelError("Price", "⚠️ Price must be greater than 0.");
            }

            // Validate available rooms
            if (package.AvailableRooms <= 0)
            {
                ModelState.AddModelError("AvailableRooms", "⚠️ Available rooms must be greater than 0.");
            }

            if (!ModelState.IsValid)
                return View(package);

            var existingPackage = await _context.TravelPackages
                .Include(p => p.WaitingList)
                .ThenInclude(w => w.User)
                .FirstOrDefaultAsync(p => p.Id == id);



            if (existingPackage == null)
                return NotFound();

            int oldRooms = existingPackage.AvailableRooms;
            int newRooms = package.AvailableRooms;
            int addedRooms = newRooms - oldRooms;

            existingPackage.Destination = package.Destination;
            existingPackage.Country = package.Country;
            existingPackage.StartDate = package.StartDate;
            existingPackage.EndDate = package.EndDate;
            existingPackage.Price = package.Price;
            existingPackage.ExtraRoomPrice = package.ExtraRoomPrice;
            existingPackage.Type = package.Type;
            existingPackage.AvailableRooms = package.AvailableRooms;
            existingPackage.IsActive = package.IsActive;
            existingPackage.AgeLimit = package.AgeLimit;
            existingPackage.TripDescription = package.TripDescription;
            existingPackage.BookingDeadline = package.BookingDeadline;
            existingPackage.RoomCapacity = package.RoomCapacity;
            existingPackage.CancellationDeadline = package.CancellationDeadline;

            if (ImageFile != null && ImageFile.Length > 0)
            {
                var imagesPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/images");
                if (!Directory.Exists(imagesPath))
                    Directory.CreateDirectory(imagesPath);

                var fileName = Guid.NewGuid().ToString() + Path.GetExtension(ImageFile.FileName);
                var path = Path.Combine(imagesPath, fileName);

                using (var stream = new FileStream(path, FileMode.Create))
                {
                    await ImageFile.CopyToAsync(stream);
                }

                existingPackage.ImagePath = "/images/" + fileName;
            }

            await _context.SaveChangesAsync();

            if (addedRooms > 0 && existingPackage.WaitingList.Any(w => w.IsActive))
            {
                await ProcessWaitingList(existingPackage, addedRooms);
            }

            TempData["Success"] = "Package updated successfully!";
            return RedirectToAction(nameof(Index));
        }


        private async Task ProcessWaitingList(TravelPackage package, int addedRooms)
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

                // Determine how many rooms we can offer
                int roomsToOffer = Math.Min(entry.RequestedRooms, availableRooms);

                if (roomsToOffer > 0)
                {
                    // Check if this is a partial offer
                    bool isPartialOffer = roomsToOffer < entry.RequestedRooms;

                    // Mark as notified
                    entry.IsNotified = true;
                    entry.NotifiedAt = DateTime.Now;
                    entry.ExpiresAt = DateTime.Now.AddHours(24); // 24-hour deadline

                    // Store offer details
                    entry.OfferedRooms = roomsToOffer;
                    entry.IsPartialOffer = isPartialOffer;
                    entry.RoomReserved = true; // Reserve these rooms
                    entry.ReservedAt = DateTime.Now;

                    // Update cart item
                    await UpdateUserCartForWaitingList(entry, package, roomsToOffer, isPartialOffer);

                    // Send notification (different message for partial vs full offer)
                    await SendWaitingListNotification(entry, package, roomsToOffer, isPartialOffer);

                    // Temporarily reduce available rooms (they're reserved for this user)
                    availableRooms -= roomsToOffer;
                    package.AvailableRooms -= roomsToOffer;

                    await _context.SaveChangesAsync();
                }
            }
        }
        private async Task SendWaitingListNotification(WaitingListEntry entry, TravelPackage package,
                                               int roomsToOffer, bool isPartialOffer)
        {
            var smtp = _configuration.GetSection("Smtp");
            var user = await _context.Users.FindAsync(entry.UserId);

            if (user == null || string.IsNullOrEmpty(user.Email)) return;

            // Get base URL for links
            var request = HttpContext.Request;
            var baseUrl = $"{request.Scheme}://{request.Host}";

            var client = new System.Net.Mail.SmtpClient(smtp["Host"], int.Parse(smtp["Port"]))
            {
                Credentials = new System.Net.NetworkCredential(smtp["Email"], smtp["Password"]),
                EnableSsl = true
            };

            string messageBody;
            string subject;

            if (isPartialOffer)
            {
                subject = $"⚠️ Partial Availability: {roomsToOffer} room(s) for {package.Destination}";
                messageBody = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin: 0; padding: 0; font-family: -apple-system, BlinkMacSystemFont, ''Segoe UI'', Roboto, ''Helvetica Neue'', Arial, sans-serif; background-color: #f5f7fa;'>
    <div style='max-width: 650px; margin: 0 auto; background-color: #ffffff;'>
        <div style='background: linear-gradient(135deg, #ffc107 0%, #ff9800 100%); padding: 40px 30px; text-align: center;'>
            <h1 style='color: white; margin: 0; font-size: 2rem; font-weight: 700;'>
                ⚠️ Partial Availability Alert
            </h1>
        </div>
        <div style='padding: 40px 30px;'>
            <div style='background: linear-gradient(135deg, #fff8e1 0%, #ffe082 100%); padding: 25px; border-radius: 12px; margin-bottom: 30px; border-left: 4px solid #ffc107;'>
                <h2 style='color: #2d3748; margin-top: 0;'>Package Information</h2>
                <p style='margin: 10px 0; color: #4a5568;'><strong style='color: #2d3748;'>📍 Destination:</strong> {package.Destination}</p>
                <p style='margin: 10px 0; color: #4a5568;'><strong style='color: #2d3748;'>🏨 You Requested:</strong> {entry.RequestedRooms} room(s)</p>
                <p style='margin: 10px 0; color: #4a5568;'><strong style='color: #2d3748;'>✅ Available Now:</strong> {roomsToOffer} room(s)</p>
                <p style='margin: 10px 0; color: #4a5568;'><strong style='color: #2d3748;'>⏰ Deadline:</strong> {entry.ExpiresAt.Value.ToString("MMMM dd, yyyy 'at' HH:mm")}</p>
            </div>
            
            <h2 style='color: #2d3748; margin-bottom: 20px;'>What would you like to do?</h2>
            
            <div style='margin: 20px 0;'>
                <div style='margin-bottom: 15px; padding: 20px; background: linear-gradient(135deg, #e8f5e9 0%, #c8e6c9 100%); border-radius: 12px; border-left: 4px solid #4caf50;'>
                    <h3 style='color: #2d3748; margin-top: 0;'>Option 1: Book {roomsToOffer} room(s) now</h3>
                    <p style='color: #4a5568; margin-bottom: 15px;'>Accept the available rooms and proceed to checkout.</p>
                    <a href='{baseUrl}/Trips/WaitingListDecision/{entry.Id}?action=accept&rooms={roomsToOffer}' 
                       style='display: inline-block; background: #4caf50; color: white; padding: 12px 24px; text-decoration: none; border-radius: 8px; font-weight: 600;'>
                        ✅ Accept & Book Now
                    </a>
                </div>
                
                <div style='margin-bottom: 15px; padding: 20px; background: linear-gradient(135deg, #e3f2fd 0%, #bbdefb 100%); border-radius: 12px; border-left: 4px solid #2196f3;'>
                    <h3 style='color: #2d3748; margin-top: 0;'>Option 2: Wait for all {entry.RequestedRooms} room(s)</h3>
                    <p style='color: #4a5568; margin-bottom: 15px;'>Stay on waiting list for your full request.</p>
                    <a href='{baseUrl}/Trips/WaitingListDecision/{entry.Id}?action=wait' 
                       style='display: inline-block; background: #2196f3; color: white; padding: 12px 24px; text-decoration: none; border-radius: 8px; font-weight: 600;'>
                        ⏱ Continue Waiting
                    </a>
                </div>
                
                <div style='padding: 20px; background: linear-gradient(135deg, #ffebee 0%, #ffcdd2 100%); border-radius: 12px; border-left: 4px solid #f44336;'>
                    <h3 style='color: #2d3748; margin-top: 0;'>Option 3: Decline this offer</h3>
                    <p style='color: #4a5568; margin-bottom: 15px;'>Remove yourself from the waiting list.</p>
                    <a href='{baseUrl}/Trips/WaitingListDecision/{entry.Id}?action=decline' 
                       style='display: inline-block; background: #f44336; color: white; padding: 12px 24px; text-decoration: none; border-radius: 8px; font-weight: 600;'>
                        ❌ Decline Offer
                    </a>
                </div>
            </div>
            
            <div style='margin-top: 30px; padding: 20px; background: #f5f5f5; border-radius: 12px; border-left: 4px solid #9e9e9e;'>
                <p style='margin: 0; font-size: 0.95rem; color: #4a5568;'>
                    <strong style='color: #2d3748;'>⏰ Important:</strong> If you don't respond within 24 hours, this offer will expire and the rooms will be offered to the next person on the waiting list.
                </p>
            </div>
        </div>
    </div>
</body>
</html>";
            }
            else
            {
                // Full availability email
                subject = $"🎉 Rooms Available: {package.Destination}";
                messageBody = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
</head>
<body style='margin: 0; padding: 0; font-family: -apple-system, BlinkMacSystemFont, ''Segoe UI'', Roboto, ''Helvetica Neue'', Arial, sans-serif; background-color: #f5f7fa;'>
    <div style='max-width: 650px; margin: 0 auto; background-color: #ffffff;'>
        <div style='background: linear-gradient(135deg, #4caf50 0%, #2e7d32 100%); padding: 40px 30px; text-align: center;'>
            <h1 style='color: white; margin: 0; font-size: 2rem; font-weight: 700;'>
                🎉 Rooms Available!
            </h1>
        </div>
        <div style='padding: 40px 30px;'>
            <div style='background: linear-gradient(135deg, #e8f5e9 0%, #c8e6c9 100%); padding: 25px; border-radius: 12px; margin-bottom: 30px; border-left: 4px solid #4caf50;'>
                <h2 style='color: #2d3748; margin-top: 0;'>Great News!</h2>
                <p style='margin: 10px 0; color: #4a5568;'><strong style='color: #2d3748;'>📍 Destination:</strong> {package.Destination}</p>
                <p style='margin: 10px 0; color: #4a5568;'><strong style='color: #2d3748;'>🏨 Available Rooms:</strong> {roomsToOffer} room(s)</p>
                <p style='margin: 10px 0; color: #4a5568;'><strong style='color: #2d3748;'>⏰ Booking Deadline:</strong> {entry.ExpiresAt.Value.ToString("MMMM dd, yyyy 'at' HH:mm")}</p>
            </div>
            
            <p style='color: #4a5568; font-size: 1.1rem; line-height: 1.6;'>
                Your requested {roomsToOffer} room(s) for <strong style='color: #2d3748;'>{package.Destination}</strong> are now available!
            </p>
            <p style='color: #4a5568; font-size: 1rem; line-height: 1.6;'>
                You have <strong style='color: #4caf50;'>24 hours</strong> to complete the booking. After that, the reservation will expire.
            </p>
            
            <div style='margin: 40px 0; text-align: center;'>
                <a href='{baseUrl}/Trips/WaitingListDecision/{entry.Id}?action=accept&rooms={roomsToOffer}' 
                   style='background: linear-gradient(135deg, #4caf50 0%, #2e7d32 100%); color: white; padding: 16px 32px; text-decoration: none; border-radius: 12px; font-size: 1.1rem; font-weight: 700; display: inline-block; box-shadow: 0 4px 15px rgba(76, 175, 80, 0.3);'>
                   ✅ Book Now
                </a>
            </div>
            
            <div style='margin-top: 30px; padding: 20px; background: #fff8e1; border-radius: 12px; border-left: 4px solid #ffc107;'>
                <p style='margin: 0; font-size: 0.95rem; color: #4a5568;'>
                    <strong style='color: #2d3748;'>⏰ Important:</strong> If you don't book within 24 hours, this reservation will expire and the rooms will be offered to the next person on the waiting list.
                </p>
            </div>
        </div>
    </div>
</body>
</html>";
            }

            var message = new System.Net.Mail.MailMessage
            {
                From = new System.Net.Mail.MailAddress(smtp["Email"], "FlyService"),
                Subject = subject,
                IsBodyHtml = true,
                Body = messageBody
            };

            message.To.Add(user.Email);
            await client.SendMailAsync(message);
        }

        private async Task UpdateUserCartForWaitingList(WaitingListEntry entry, TravelPackage package, int roomsToOffer, bool isPartialOffer)
        {
            var cartItem = await _context.CartItems
                .FirstOrDefaultAsync(c => c.UserId == entry.UserId &&
                                         c.TravelPackageId == package.Id &&
                                         c.IsWaitingListItem);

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
                    PurchaseDeadline = DateTime.Now.AddHours(24),
                    // Store original requested rooms for reference
                    // We'll add a property for this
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
        }
        private async Task SendWaitingListNotification(WaitingListEntry entry, TravelPackage package, int roomsToOffer)
        {
            var smtp = _configuration.GetSection("Smtp");
            var user = await _context.Users.FindAsync(entry.UserId);

            if (user == null || string.IsNullOrEmpty(user.Email)) return;

            // Get base URL for links
            var request = HttpContext.Request;
            var baseUrl = $"{request.Scheme}://{request.Host}";

            var client = new System.Net.Mail.SmtpClient(smtp["Host"], int.Parse(smtp["Port"]))
            {
                Credentials = new System.Net.NetworkCredential(smtp["Email"], smtp["Password"]),
                EnableSsl = true
            };

            string messageBody;
            string subject;

            if (roomsToOffer < entry.RequestedRooms)
            {
                subject = $"⚠️ Partial Availability: {package.Destination}";
                messageBody = $@"
            <h2>Partial Room Availability!</h2>
            <p>Hello {user.Username},</p>
            <p>We have <b>{roomsToOffer}</b> room(s) available for your requested trip to <b>{package.Destination}</b>.</p>
            <p>You originally requested <b>{entry.RequestedRooms}</b> room(s), but only <b>{roomsToOffer}</b> are currently available.</p>
            <p><strong>You have two options:</strong></p>
            <ol>
                <li><b>Book the available {roomsToOffer} room(s) now</b> (24-hour deadline)</li>
                <li><b>Stay on the waiting list</b> for your full request of {entry.RequestedRooms} room(s)</li>
            </ol>
            <p>You have 24 hours to decide. If you don't choose, you'll be removed from the waiting list.</p>
            <div style='margin: 20px 0;'>
                <a href='{baseUrl}/Trips/WaitingListDecision/{entry.Id}?action=accept&rooms={roomsToOffer}' 
                   style='background:#28a745;color:white;padding:10px 20px;text-decoration:none;border-radius:5px;margin-right:10px;'>
                   Book Available Rooms
                </a>
                <a href='{baseUrl}/Trips/WaitingListDecision/{entry.Id}?action=wait' 
                   style='background:#ffc107;color:black;padding:10px 20px;text-decoration:none;border-radius:5px;'>
                   Wait for Full Request
                </a>
            </div>";
            }
            else
            {
                subject = $"🎉 Rooms Available: {package.Destination}";
                messageBody = $@"
            <h2>Room Available!</h2>
            <p>Hello {user.Username},</p>
            <p>Your requested <b>{roomsToOffer}</b> room(s) for <b>{package.Destination}</b> are now available!</p>
            <p>You have 24 hours to complete the booking. After that, the reservation will expire.</p>
            <div style='margin: 20px 0;'>
                <a href='{baseUrl}/Trips/Book/{package.Id}?waitingListEntryId={entry.Id}' 
                   style='background:#28a745;color:white;padding:10px 20px;text-decoration:none;border-radius:5px;'>
                   Book Now
                </a>
            </div>";
            }

            var message = new System.Net.Mail.MailMessage
            {
                From = new System.Net.Mail.MailAddress(smtp["Email"], "FlyService"),
                Subject = subject,
                IsBodyHtml = true,
                Body = messageBody
            };

            message.To.Add(user.Email);
            await client.SendMailAsync(message);
        }
        private async Task UpdateUserCartForWaitingList(WaitingListEntry entry, TravelPackage package, int roomsToOffer)
        {
            // Find existing cart item for this waiting list
            var cartItem = await _context.CartItems
                .FirstOrDefaultAsync(c => c.UserId == entry.UserId &&
                                         c.TravelPackageId == package.Id &&
                                         c.WaitingListEntryId == entry.Id);

            if (cartItem == null)
            {
                // Create new cart item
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
                // Update existing cart item
                cartItem.NumberOfRooms = roomsToOffer;
                cartItem.NumberOfPeople = roomsToOffer * 2;
                cartItem.AvailableForPurchase = true;
                cartItem.PurchaseDeadline = DateTime.Now.AddHours(24);
                _context.CartItems.Update(cartItem);
            }
        }


      


        // POST: Save edits
        
        private async Task SendPackageAvailableEmail(string toEmail, TravelPackage package)
        {
            var smtp = _configuration.GetSection("Smtp");
            var client = new System.Net.Mail.SmtpClient(smtp["Host"], int.Parse(smtp["Port"]))
            {
                Credentials = new System.Net.NetworkCredential(smtp["Email"], smtp["Password"]),
                EnableSsl = true
            };

            var message = new System.Net.Mail.MailMessage
            {
                From = new System.Net.Mail.MailAddress(smtp["Email"], "FlyService"),
                Subject = $"Room Available for {package.Destination}",
                IsBodyHtml = true,
                Body = $@"
                    <h2>Room Available!</h2>
                    <p>A spot has opened up for the trip to <b>{package.Destination}</b>.</p>
                    <p>Hurry and book now before it’s taken!</p>"
            };

            message.To.Add(toEmail);
            await client.SendMailAsync(message);
        }





        private async Task SendPackageRemovedEmail(string toEmail, string destination)
        {
            var smtp = _configuration.GetSection("Smtp");

            var client = new System.Net.Mail.SmtpClient(smtp["Host"], int.Parse(smtp["Port"]))
            {
                Credentials = new System.Net.NetworkCredential(
                    smtp["Email"],
                    smtp["Password"]
                ),
                EnableSsl = true
            };

            var message = new System.Net.Mail.MailMessage
            {
                From = new System.Net.Mail.MailAddress(smtp["Email"], "FlyService"),
                Subject = $"Trip '{destination}' is no longer available",
                IsBodyHtml = true,
                Body = $@"
            <h2>Trip Removed</h2>
            <p>Dear Customer,</p>
            <p>We are sorry to inform you that the travel package to <b>{destination}</b> is no longer available for booking.</p>
            <p>The trip has been removed from your cart automatically.</p>
            <br/>
            <p>Thank you for choosing <b>FlyService ✈</b></p>"
            };

            message.To.Add(toEmail);

            await client.SendMailAsync(message);
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var package = await _context.TravelPackages
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (package == null) return NotFound();

            // 1️⃣ Handle CartItems first
            var cartItems = await _context.CartItems
                .Include(ci => ci.User) // Assuming CartItem has a navigation to User
                .Where(ci => ci.TravelPackageId == id)
                .ToListAsync();

            foreach (var cartItem in cartItems)
            {
                // 2️⃣ Send email to user
                if (!string.IsNullOrEmpty(cartItem.User.Email))
                {
                    await SendPackageRemovedEmail(cartItem.User.Email, package.Destination);
                }

                // 3️⃣ Delete cart item
                _context.CartItems.Remove(cartItem);
            }

            // 4️⃣ Delete related discounts
            if (package.Discounts != null && package.Discounts.Any())
            {
                _context.Discounts.RemoveRange(package.Discounts);
            }

            // 5️⃣ Delete the package
            _context.TravelPackages.Remove(package);

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Package '{package.Destination}' deleted successfully!";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> ChangePrice(int id)
        {
            var package = await _context.TravelPackages
                .Include(p => p.Discounts)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (package == null) return NotFound();

            return View(package);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePrice(int id, decimal price, decimal extraRoomPrice)
        {
            // 1️⃣ LOAD EXISTING ROW (tracked)
            var package = await _context.TravelPackages
                .FirstOrDefaultAsync(p => p.Id == id);

            if (package == null)
                return NotFound();

            // 2️⃣ UPDATE ONLY REQUIRED FIELDS
            package.Price = price;
            package.ExtraRoomPrice = extraRoomPrice;

            // 3️⃣ SAVE (EF WILL RUN UPDATE, NOT INSERT)
            await _context.SaveChangesAsync();

            TempData["Success"] = "Package prices updated successfully!";
            return RedirectToAction(nameof(ChangePrice), new { id });
        }


        public async Task<IActionResult> Index(
            string? search,
            string? country,
            string? type,
            decimal? minPrice,
            decimal? maxPrice,
            string? startDate,
            string? endDate,
            bool? activeOnly,
            bool? discountedOnly,
            string? sortOrder)
        {
            var query = _context.TravelPackages
                .Include(p => p.Discounts)
                .Include(p => p.WaitingList)
                .AsQueryable();

            // Search filter
            if (!string.IsNullOrWhiteSpace(search))
            {
                search = search.ToLower();
                query = query.Where(p =>
                    p.Destination.ToLower().Contains(search) ||
                    p.Country.ToLower().Contains(search) ||
                    (p.TripDescription != null && p.TripDescription.ToLower().Contains(search)));
            }

            // Country filter
            if (!string.IsNullOrWhiteSpace(country))
            {
                query = query.Where(p => p.Country.ToLower().Contains(country.ToLower()));
            }

            // Type filter
            if (!string.IsNullOrWhiteSpace(type) && Enum.TryParse<PackageType>(type, out var packageType))
            {
                query = query.Where(p => p.Type == packageType);
            }

            // Price filter
            if (minPrice.HasValue)
            {
                query = query.Where(p => p.Price >= minPrice.Value);
            }
            if (maxPrice.HasValue)
            {
                query = query.Where(p => p.Price <= maxPrice.Value);
            }

            // Date filter
            if (!string.IsNullOrWhiteSpace(startDate) && DateTime.TryParse(startDate, out var start))
            {
                query = query.Where(p => p.StartDate >= start);
            }
            if (!string.IsNullOrWhiteSpace(endDate) && DateTime.TryParse(endDate, out var end))
            {
                query = query.Where(p => p.EndDate <= end);
            }

            // Active only filter
            if (activeOnly == true)
            {
                query = query.Where(p => p.IsActive);
            }

            // Sorting
            query = sortOrder switch
            {
                "date_desc" => query.OrderByDescending(p => p.StartDate),
                "price_asc" => query.OrderBy(p => p.Price),
                "price_desc" => query.OrderByDescending(p => p.Price),
                "name_asc" => query.OrderBy(p => p.Destination),
                "name_desc" => query.OrderByDescending(p => p.Destination),
                "rooms_asc" => query.OrderBy(p => p.AvailableRooms),
                "rooms_desc" => query.OrderByDescending(p => p.AvailableRooms),
                "category" => query.OrderBy(p => p.Type),
                _ => query.OrderBy(p => p.StartDate) // default: date_asc
            };

            var packages = await query.ToListAsync();

            // Filter discounted only (after loading)
            if (discountedOnly == true)
            {
                var now = DateTime.Now;
                packages = packages.Where(p =>
                    p.Discounts != null &&
                    p.Discounts.Any(d => d.StartDate <= now && d.EndDate >= now))
                    .ToList();
            }

            foreach (var package in packages)
            {
                var activeDiscount = await _context.Discounts
                    .Where(d => d.TravelPackageId == package.Id &&
                           d.StartDate <= DateTime.Now &&
                           d.EndDate >= DateTime.Now)
                    .OrderByDescending(d => d.EndDate)
                    .FirstOrDefaultAsync();

                ViewData[$"ActiveDiscount_{package.Id}"] = activeDiscount;
            }

            // Pass filter values to view
            ViewBag.Search = search;
            ViewBag.Country = country;
            ViewBag.Type = type;
            ViewBag.MinPrice = minPrice;
            ViewBag.MaxPrice = maxPrice;
            ViewBag.StartDate = startDate;
            ViewBag.EndDate = endDate;
            ViewBag.ActiveOnly = activeOnly;
            ViewBag.DiscountedOnly = discountedOnly;
            ViewBag.SortOrder = sortOrder ?? "date_asc";

            // Statistics
            ViewBag.TotalPackages = await _context.TravelPackages.CountAsync();
            ViewBag.ActivePackages = await _context.TravelPackages.CountAsync(p => p.IsActive);
            ViewBag.TotalRooms = await _context.TravelPackages.SumAsync(p => p.AvailableRooms);
            ViewBag.WaitingListCount = await _context.WaitingListEntries.CountAsync(w => w.IsActive);

            return View(packages);
        }

        public IActionResult Create()
        {
            return View(new TravelPackage());
        }
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(TravelPackage package, IFormFile ImageFile)
        {
            var today = DateTime.Now.Date;

            // Validate dates are not in the past
            if (package.StartDate.Date < today)
            {
                ModelState.AddModelError("StartDate", "⚠️ Start date cannot be in the past. Please select a future date.");
            }

            if (package.EndDate.Date < today)
            {
                ModelState.AddModelError("EndDate", "⚠️ End date cannot be in the past. Please select a future date.");
            }

            if (package.BookingDeadline.Date < today)
            {
                ModelState.AddModelError("BookingDeadline", "⚠️ Booking deadline cannot be in the past. Please select a future date.");
            }

            // Validate date ranges
            if (package.EndDate <= package.StartDate)
            {
                ModelState.AddModelError("EndDate", "⚠️ End date must be after start date.");
            }

            if (package.BookingDeadline >= package.StartDate)
            {
                ModelState.AddModelError("BookingDeadline", "⚠️ Last booking date must be before the trip start date.");
            }

            // Cancellation deadline validation
            if (!package.CancellationDeadline.HasValue)
            {
                package.CancellationDeadline = package.StartDate.AddDays(-1);
                ModelState.Remove(nameof(package.CancellationDeadline));
            }
            else if (package.CancellationDeadline.Value > package.StartDate)
            {
                ModelState.AddModelError("CancellationDeadline", "⚠️ Cancellation deadline must be on or before the trip start date.");
            }

            // Validate price
            if (package.Price <= 0)
            {
                ModelState.AddModelError("Price", "⚠️ Price must be greater than 0.");
            }

            // Validate available rooms
            if (package.AvailableRooms <= 0)
            {
                ModelState.AddModelError("AvailableRooms", "⚠️ Available rooms must be greater than 0.");
            }

            if (!ModelState.IsValid)
            {
                return View(package);
            }

            // Image Upload
            if (ImageFile != null && ImageFile.Length > 0)
            {
                var imagesPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/images");
                if (!Directory.Exists(imagesPath))
                {
                    Directory.CreateDirectory(imagesPath);
                }

                var fileName = Guid.NewGuid().ToString() + Path.GetExtension(ImageFile.FileName);
                var path = Path.Combine("wwwroot/images", fileName);

                using (var stream = new FileStream(path, FileMode.Create))
                {
                    await ImageFile.CopyToAsync(stream);
                }

                package.ImagePath = "/images/" + fileName;
            }
            else
            {
                package.ImagePath = "/images/default-package.jpg";
            }

            // Default values
            package.IsActive = true;

            _context.TravelPackages.Add(package);
            await _context.SaveChangesAsync();

            TempData["Success"] = "Travel package successfully added!";
            return RedirectToAction("Index");
        }

        private async Task CleanupExpiredWaitingListEntries()
        {
            var expiredEntries = await _context.WaitingListEntries
                .Include(w => w.TravelPackage)
                .Where(w => w.ExpiresAt.HasValue &&
                           w.ExpiresAt < DateTime.Now &&
                           w.IsNotified &&
                           w.IsActive &&
                           w.RoomReserved) // Only those with reserved rooms
                .ToListAsync();

            foreach (var entry in expiredEntries)
            {
                // Release reserved rooms
                if (entry.RoomReserved && entry.OfferedRooms.HasValue)
                {
                    entry.TravelPackage.AvailableRooms += entry.OfferedRooms.Value;
                    entry.RoomReserved = false;
                }

                // Deactivate the entry
                entry.IsActive = false;
                entry.IsNotified = false;

                // Remove or update cart item
                var cartItem = await _context.CartItems
                    .FirstOrDefaultAsync(c => c.WaitingListEntryId == entry.Id);

                if (cartItem != null)
                {
                    _context.CartItems.Remove(cartItem);
                }
            }

            if (expiredEntries.Any())
            {
                await _context.SaveChangesAsync();

                // Process next in line for each package
                var packageIds = expiredEntries.Select(e => e.TravelPackageId).Distinct();
                foreach (var packageId in packageIds)
                {
                    var package = await _context.TravelPackages.FindAsync(packageId);
                    if (package != null)
                    {
                        // Offer to next person
                        await ProcessWaitingList(package, 0);
                    }
                }
            }
        }
    }
}