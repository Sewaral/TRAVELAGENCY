using flyservice.Data;
using flyservice.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Mail;

namespace flyservice.Services
{
    public class FlightReminderService : BackgroundService
    {
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger<FlightReminderService> _logger;
        private readonly IConfiguration _configuration;
        private readonly TimeSpan _checkInterval = TimeSpan.FromHours(6); // Check every 6 hours

        public FlightReminderService(
            IServiceProvider serviceProvider,
            ILogger<FlightReminderService> logger,
            IConfiguration configuration)
        {
            _serviceProvider = serviceProvider;
            _logger = logger;
            _configuration = configuration;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Flight Reminder Service started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_checkInterval, stoppingToken);

                    using (var scope = _serviceProvider.CreateScope())
                    {
                        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                        await SendFlightReminders(context);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    _logger.LogInformation("Flight Reminder Service stopping.");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error in flight reminder service");
                }
            }
        }

        private async Task SendFlightReminders(ApplicationDbContext context)
        {
            try
            {
                _logger.LogInformation("Checking for flights that need reminders...");

                // Calculate the date 5 days from now
                var targetDate = DateTime.Now.Date.AddDays(5);
                var nextDay = targetDate.AddDays(1);

                // Find all paid orders with trips starting in 5 days
                var ordersToRemind = await context.Orders
                    .Include(o => o.User)
                    .Include(o => o.OrderItems)
                        .ThenInclude(oi => oi.TravelPackage)
                    .Where(o => o.IsPaid &&
                               o.OrderItems.Any(oi => oi.TravelPackage != null &&
                                                     oi.TravelPackage.StartDate.Date >= targetDate &&
                                                     oi.TravelPackage.StartDate.Date < nextDay &&
                                                     !oi.IsCancelled))
                    .ToListAsync();

                if (!ordersToRemind.Any())
                {
                    _logger.LogInformation("No flights found that need reminders.");
                    return;
                }

                int remindersSent = 0;

                foreach (var order in ordersToRemind)
                {
                    var user = order.User;
                    if (user == null || string.IsNullOrWhiteSpace(user.Email))
                    {
                        _logger.LogWarning($"Order {order.Id} has no valid user email.");
                        continue;
                    }

                    // Get trips starting in 5 days for this order
                    var upcomingTrips = order.OrderItems
                        .Where(oi => oi.TravelPackage != null &&
                                    oi.TravelPackage.StartDate.Date >= targetDate &&
                                    oi.TravelPackage.StartDate.Date < nextDay &&
                                    !oi.IsCancelled)
                        .Select(oi => oi.TravelPackage)
                        .Distinct()
                        .ToList();

                    if (!upcomingTrips.Any())
                        continue;

                    try
                    {
                        await SendReminderEmail(user, upcomingTrips, order);
                        remindersSent++;
                        _logger.LogInformation($"Flight reminder sent to {user.Email} for order {order.Id}");
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, $"Failed to send reminder email to {user.Email} for order {order.Id}");
                    }
                }

                if (remindersSent > 0)
                {
                    _logger.LogInformation($"Sent {remindersSent} flight reminder email(s).");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during flight reminder check");
            }
        }

        private async Task SendReminderEmail(User user, List<TravelPackage> trips, Order order)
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
                _logger.LogWarning("SMTP config missing/invalid.");
                return;
            }

            var tripsHtml = trips.Select(trip => $@"
                <div style='background: linear-gradient(135deg, #667eea 0%, #764ba2 100%); padding: 25px; border-radius: 15px; margin-bottom: 20px; color: white; box-shadow: 0 4px 15px rgba(102, 126, 234, 0.3);'>
                    <h3 style='margin: 0 0 20px 0; color: white; font-size: 1.5rem; font-weight: 700;'>
                        ✈️ {trip.Destination}
                    </h3>
                    <div style='background: rgba(255,255,255,0.25); padding: 18px; border-radius: 10px; backdrop-filter: blur(10px);'>
                        <div style='display: flex; align-items: center; margin-bottom: 12px;'>
                            <span style='font-size: 1.2rem; margin-right: 10px;'>📍</span>
                            <div>
                                <strong style='font-size: 1.1rem;'>{trip.Destination}</strong>
                                <p style='margin: 2px 0 0 0; opacity: 0.9; font-size: 0.95rem;'>{trip.Country}</p>
                            </div>
                        </div>
                        <div style='display: flex; align-items: center; margin-bottom: 12px;'>
                            <span style='font-size: 1.2rem; margin-right: 10px;'>📅</span>
                            <div>
                                <strong>Departure:</strong> {trip.StartDate:MMMM dd, yyyy}
                            </div>
                        </div>
                        <div style='display: flex; align-items: center; margin-bottom: 12px;'>
                            <span style='font-size: 1.2rem; margin-right: 10px;'>📅</span>
                            <div>
                                <strong>Return:</strong> {trip.EndDate:MMMM dd, yyyy}
                            </div>
                        </div>
                        <div style='display: flex; align-items: center; margin-top: 15px; padding-top: 15px; border-top: 1px solid rgba(255,255,255,0.3);'>
                            <span style='font-size: 1.3rem; margin-right: 10px;'>⏰</span>
                            <div>
                                <strong style='font-size: 1.1rem;'>Only 5 days until your trip!</strong>
                            </div>
                        </div>
                    </div>
                </div>").ToList();

            var orderItems = order.OrderItems
                .Where(oi => trips.Any(t => t.Id == oi.TravelPackageId))
                .ToList();

            var itemsDetails = orderItems.Select(oi => $@"
                <div style='background: linear-gradient(135deg, #f8f9fa 0%, #e9ecef 100%); padding: 18px; border-radius: 10px; margin-bottom: 12px; border-left: 4px solid #667eea; box-shadow: 0 2px 8px rgba(0,0,0,0.1);'>
                    <p style='margin: 0 0 10px 0; font-size: 1.1rem; font-weight: 600; color: #2d3748;'>
                        📦 {oi.TravelPackage?.Destination}
                    </p>
                    <div style='display: flex; gap: 20px; color: #4a5568; font-size: 0.95rem;'>
                        <span>🏨 <strong>{oi.NumberOfRooms}</strong> {(oi.NumberOfRooms == 1 ? "Room" : "Rooms")}</span>
                        <span>👥 <strong>{oi.NumberOfPeople}</strong> {(oi.NumberOfPeople == 1 ? "Person" : "People")}</span>
                    </div>
                </div>").ToList();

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
                Subject = $"✈️ Flight Reminder: Your Trip is in 5 Days!",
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
                ✈️ Flight Reminder
            </h1>
            <p style='color: rgba(255,255,255,0.9); margin: 15px 0 0 0; font-size: 1.2rem; font-weight: 600;'>
                Your Trip is in 5 Days!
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
                    We're excited to remind you that your upcoming trip is just <strong style='color: #667eea; font-size: 1.2rem;'>5 days away</strong>! 🎉
                </p>
            </div>

            <!-- Trip Information -->
            <h2 style='color: #2d3748; margin-bottom: 20px; font-size: 1.5rem;'>
                <i class='bi bi-calendar-check' style='margin-right: 8px; color: #667eea;'></i>
                Your Upcoming Trip(s)
            </h2>
            {string.Join("", tripsHtml)}

            <!-- Booking Details -->
            <h2 style='color: #2d3748; margin-top: 40px; margin-bottom: 20px; font-size: 1.5rem;'>
                <i class='bi bi-receipt' style='margin-right: 8px; color: #667eea;'></i>
                Booking Details
            </h2>
            {string.Join("", itemsDetails)}

            <!-- Important Information -->
            <div style='background: linear-gradient(135deg, #fff8e1 0%, #ffe082 100%); padding: 25px; border-radius: 12px; margin-top: 30px; border-left: 4px solid #ffc107;'>
                <h3 style='color: #2d3748; margin-top: 0;'>
                    <i class='bi bi-info-circle' style='margin-right: 8px; color: #ffc107;'></i>
                    Important Reminders
                </h3>
                <ul style='color: #4a5568; line-height: 1.8; margin: 10px 0; padding-left: 20px;'>
                    <li>Make sure your passport and travel documents are ready</li>
                    <li>Check your flight times and airport information</li>
                    <li>Pack according to the weather forecast for your destination</li>
                    <li>Confirm your hotel check-in time</li>
                    <li>Review your travel insurance coverage</li>
                </ul>
            </div>

            <!-- Support -->
            <div style='background: linear-gradient(135deg, #e3f2fd 0%, #bbdefb 100%); padding: 20px; border-radius: 12px; margin-top: 30px; border-left: 4px solid #2196f3;'>
                <p style='margin: 0; color: #2d3748; font-size: 1rem;'>
                    <strong>Need Help?</strong> If you have any questions or need assistance, please don't hesitate to contact our support team.
                </p>
            </div>

            <!-- Footer -->
            <div style='margin-top: 40px; padding-top: 30px; border-top: 2px solid #e9ecef; text-align: center;'>
                <p style='color: #4a5568; margin: 10px 0; font-size: 1rem;'>
                    We're looking forward to making your trip unforgettable!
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
    }
}
