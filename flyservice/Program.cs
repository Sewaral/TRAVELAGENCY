using flyservice.Data;
using flyservice.Models;
using flyservice.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;

var builder = WebApplication.CreateBuilder(args);

// ================= SERVICES =================

builder.Services.AddControllersWithViews();

// Database
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Session (REQUIRED)
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(2);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// Authentication (REQUIRED even if custom login)
builder.Services.AddAuthentication();

// Background Services
builder.Services.AddHostedService<WaitingListCleanupService>();
builder.Services.AddHostedService<FlightReminderService>();

var app = builder.Build();

// ================= DATABASE =================
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    db.Database.Migrate();

    // Seed default travel packages if none exist (ready-made trips)
    if (!db.TravelPackages.Any())
    {
        var now = DateTime.Now;
        var baseStart = now.Date.AddDays(10);

        var seedPackages = new List<TravelPackage>
        {
            new TravelPackage
            {
                Destination = "Paris Getaway",
                Country = "France",
                StartDate = baseStart,
                EndDate = baseStart.AddDays(5),
                Price = 3200m,
                ExtraRoomPrice = 900m,
                AvailableRooms = 15,
                Type = PackageType.Luxury,
                AgeLimit = null,
                TripDescription = "Enjoy a romantic escape in Paris with guided city tours, Seine river cruise, and free time for shopping on the Champs-Élysées.",
                BookingDeadline = baseStart.AddDays(-3),
                CancellationDeadline = baseStart.AddDays(-5),
                RoomCapacity = 2,
                ImagePath = "/images/39f4ccf7-92b6-46a7-8f11-1dedbb8903bb.webp",
                IsActive = true
            },
            new TravelPackage
            {
                Destination = "Family Fun in Dubai",
                Country = "United Arab Emirates",
                StartDate = baseStart.AddDays(7),
                EndDate = baseStart.AddDays(12),
                Price = 2800m,
                ExtraRoomPrice = 750m,
                AvailableRooms = 20,
                Type = PackageType.Family,
                AgeLimit = null,
                TripDescription = "Five nights in Dubai with theme park access, desert safari, and family‑friendly hotel near major attractions.",
                BookingDeadline = baseStart.AddDays(3),
                CancellationDeadline = baseStart.AddDays(1),
                RoomCapacity = 3,
                ImagePath = "/images/7dec77a2-59d0-47b5-a184-c0833ad341f7.webp",
                IsActive = true
            },
            new TravelPackage
            {
                Destination = "Maldives Honeymoon Escape",
                Country = "Maldives",
                StartDate = baseStart.AddDays(20),
                EndDate = baseStart.AddDays(27),
                Price = 5400m,
                ExtraRoomPrice = 1200m,
                AvailableRooms = 8,
                Type = PackageType.Honeymoon,
                AgeLimit = 18,
                TripDescription = "Overwater villa stay with romantic dinners, spa session for two, and private island excursions.",
                BookingDeadline = baseStart.AddDays(10),
                CancellationDeadline = baseStart.AddDays(5),
                RoomCapacity = 2,
                ImagePath = "/images/3616bf78-830c-472f-a04e-63a8617486d0.webp",
                IsActive = true
            },
            new TravelPackage
            {
                Destination = "Swiss Alps Adventure",
                Country = "Switzerland",
                StartDate = baseStart.AddDays(15),
                EndDate = baseStart.AddDays(21),
                Price = 3900m,
                ExtraRoomPrice = 950m,
                AvailableRooms = 12,
                Type = PackageType.Adventure,
                AgeLimit = 16,
                TripDescription = "Mountain hiking, cable car rides, and scenic train journeys across the Swiss Alps.",
                BookingDeadline = baseStart.AddDays(8),
                CancellationDeadline = baseStart.AddDays(4),
                RoomCapacity = 2,
                ImagePath = "/images/987ca8b2-0da1-4865-ba68-3587c50fea11.webp",
                IsActive = true
            },
            new TravelPackage
            {
                Destination = "Mediterranean Cruise",
                Country = "Italy & Greece",
                StartDate = baseStart.AddDays(25),
                EndDate = baseStart.AddDays(33),
                Price = 4600m,
                ExtraRoomPrice = 1000m,
                AvailableRooms = 25,
                Type = PackageType.Cruise,
                AgeLimit = null,
                TripDescription = "Eight‑day cruise visiting iconic Mediterranean ports with full‑board dining and onboard entertainment.",
                BookingDeadline = baseStart.AddDays(14),
                CancellationDeadline = baseStart.AddDays(9),
                RoomCapacity = 2,
                ImagePath = "/images/4f5e5a1d-2a36-4122-b062-3d6038a2b39f.webp",
                IsActive = true
            },
            new TravelPackage
            {
                Destination = "Bali Wellness Retreat",
                Country = "Indonesia",
                StartDate = baseStart.AddDays(18),
                EndDate = baseStart.AddDays(25),
                Price = 3100m,
                ExtraRoomPrice = 700m,
                AvailableRooms = 18,
                Type = PackageType.Luxury,
                AgeLimit = null,
                TripDescription = "Relaxing week in Bali with daily yoga, spa treatments, and cultural tours to temples and rice terraces.",
                BookingDeadline = baseStart.AddDays(9),
                CancellationDeadline = baseStart.AddDays(6),
                RoomCapacity = 2,
                ImagePath = "/images/7c3b3fbc-ce20-4bb6-a688-fdea6d18537b.webp",
                IsActive = true
            }
        };

        db.TravelPackages.AddRange(seedPackages);
        db.SaveChanges();
    }
}

// ================= PIPELINE =================

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseSession();            // ✅ Session
app.UseAuthentication();     // ✅ REQUIRED
app.UseAuthorization();      // ✅ Authorization AFTER authentication

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
