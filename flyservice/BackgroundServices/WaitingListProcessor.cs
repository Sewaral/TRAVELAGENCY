using flyservice.Data;
using flyservice.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using System.Net;
using System.Net.Mail;

namespace flyservice.Services
{
    public class WaitingListCleanupService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<WaitingListCleanupService> _logger;
        private readonly IConfiguration _configuration;
        private readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(30); // Check every 30 minutes

        public WaitingListCleanupService(IServiceProvider serviceProvider, ILogger<WaitingListCleanupService> logger, IConfiguration configuration)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
            _configuration = configuration;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Waiting List Cleanup Service started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_checkInterval, stoppingToken);

                    using (var scope = _serviceProvider.CreateScope())
                    {
                        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                        await CleanupExpiredItems(context);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    _logger.LogInformation("Waiting List Cleanup Service stopping.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in waiting list cleanup service");
                }
            }
        }

        private async Task CleanupExpiredItems(ApplicationDbContext context)
        {
            try
            {
                _logger.LogInformation("Starting waiting list cleanup...");

                var now = DateTime.Now;
                int cleanedItems = 0;

                // 1. Cleanup expired cart items with waiting list entries
                var expiredCartItems = await context.CartItems
                    .Include(c => c.WaitingListEntry)
                    .Where(c => c.IsWaitingListItem &&
                               c.AvailableForPurchase &&
                               c.PurchaseDeadline.HasValue &&
                               c.PurchaseDeadline < now)
                    .ToListAsync();

                foreach (var cartItem in expiredCartItems)
                {
                    if (cartItem.WaitingListEntry != null)
                    {
                        // Return rooms to available pool
                        var package = await context.TravelPackages
                            .FirstOrDefaultAsync(p => p.Id == cartItem.TravelPackageId);

                        if (package != null)
                        {
                            package.AvailableRooms += cartItem.NumberOfRooms;
                            context.TravelPackages.Update(package);
                        }

                        // Remove waiting list entry
                        cartItem.WaitingListEntry.IsActive = false;
                        cartItem.WaitingListEntry.CancelledAt = now;
                        cleanedItems++;
                    }

                    // Remove expired cart item
                    context.CartItems.Remove(cartItem);
                    cleanedItems++;
                }

                // 2. Cleanup expired waiting list entries without cart items
                var expiredWaitingEntries = await context.WaitingListEntries
                    .Include(w => w.TravelPackage)
                    .Where(w => w.IsActive &&
                               w.IsNotified &&
                               w.ExpiresAt.HasValue &&
                               w.ExpiresAt < now)
                    .ToListAsync();

                foreach (var entry in expiredWaitingEntries)
                {
                    if (entry.TravelPackage != null)
                    {
                        entry.TravelPackage.AvailableRooms += entry.RequestedRooms;
                        context.TravelPackages.Update(entry.TravelPackage);
                    }
                    entry.IsActive = false;
                    entry.CancelledAt = now;
                    cleanedItems++;
                }

                // 3. Cleanup cart items without waiting list entries that are expired
                var orphanedCartItems = await context.CartItems
                    .Where(c => c.IsWaitingListItem &&
                               !c.WaitingListEntryId.HasValue &&
                               c.PurchaseDeadline.HasValue &&
                               c.PurchaseDeadline < now)
                    .ToListAsync();

                foreach (var item in orphanedCartItems)
                {
                    var package = await context.TravelPackages
                        .FirstOrDefaultAsync(p => p.Id == item.TravelPackageId);

                    if (package != null)
                    {
                        package.AvailableRooms += item.NumberOfRooms;
                        context.TravelPackages.Update(package);
                    }

                    context.CartItems.Remove(item);
                    cleanedItems++;
                }

                if (cleanedItems > 0)
                {
                    await context.SaveChangesAsync();
                    _logger.LogInformation($"Cleaned up {cleanedItems} expired waiting list items.");

                    // After cleanup, check if we can notify next in line
                    await ProcessNextInWaitingList(context);
                }
                else
                {
                    _logger.LogInformation("No expired waiting list items to clean up.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during waiting list cleanup");
            }
        }

        private async Task ProcessNextInWaitingList(ApplicationDbContext context)
        {
            // Find packages with available rooms after cleanup
            var packagesWithRooms = await context.TravelPackages
                .Where(p => p.AvailableRooms > 0 && p.IsActive)
                .Include(p => p.WaitingList)
                .ToListAsync();

            foreach (var package in packagesWithRooms)
            {
                if (package.WaitingList.Any(w => w.IsActive && !w.IsNotified))
                {
                    // Call the same logic as in Edit method
                    var waitingEntries = package.WaitingList
                        .Where(w => w.IsActive && !w.IsNotified)
                        .OrderBy(w => w.JoinedAt)
                        .ToList();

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

                            // Update cart item
                            var cartItem = await context.CartItems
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
                                await context.CartItems.AddAsync(cartItem);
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
                                context.CartItems.Update(cartItem);
                            }

                            // Reduce available rooms
                            package.AvailableRooms -= roomsToOffer;
                            availableRooms -= roomsToOffer;

                            // Send email notification
                            try
                            {
                                await SendRoomAvailableEmail(entry, package, roomsToOffer);
                                _logger.LogInformation($"Notified user {entry.UserId} for package {package.Destination}, rooms: {roomsToOffer}");
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError(ex, $"Failed to send email notification to user {entry.UserId}");
                            }
                        }
                    }
                }
            }

            if (packagesWithRooms.Any(p => p.WaitingList.Any(w => w.IsActive && !w.IsNotified)))
            {
                await context.SaveChangesAsync();
            }
        }

        private async Task SendRoomAvailableEmail(WaitingListEntry entry, TravelPackage package, int roomsOffered)
        {
            var user = await GetUserAsync(entry.UserId);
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
                    _logger.LogWarning("SMTP config missing/invalid for waiting list notification.");
                    return;
                }

                using var client = new SmtpClient(host, port)
                {
                    EnableSsl = true,
                    UseDefaultCredentials = false,
                    Credentials = new NetworkCredential(fromEmail, pass),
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
                _logger.LogInformation($"Room available email sent to {user.Email} for package {package.Destination}");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Error sending room available email to user {entry.UserId}");
            }
        }

        private async Task<User?> GetUserAsync(int userId)
        {
            using var scope = _serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await context.Users.FindAsync(userId);
        }
    }
}