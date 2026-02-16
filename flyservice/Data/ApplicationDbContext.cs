using flyservice.Models;
using Microsoft.EntityFrameworkCore;

namespace flyservice.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<WaitingListEntry> WaitingListEntries { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<TravelPackage> TravelPackages { get; set; }
        public DbSet<Discount> Discounts { get; set; }
        public DbSet<CartItem> CartItems { get; set; }
        public DbSet<Order> Orders { get; set; }
        public DbSet<OrderItem> OrderItems { get; set; }
        public DbSet<Booking> Bookings { get; set; }


        public DbSet<TripReview> TripReviews { get; set; }
        public DbSet<SiteFeedback> SiteFeedbacks { get; set; }
        public DbSet<Notification> Notifications { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Configure decimal precision for all decimal properties
            modelBuilder.Entity<TravelPackage>()
                .Property(p => p.Price)
                .HasPrecision(18, 2);

            modelBuilder.Entity<TravelPackage>()
                .Property(p => p.ExtraRoomPrice)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Discount>()
                .Property(d => d.NewPrice)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Discount>()
                .Property(d => d.OriginalPrice)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Discount>()
                .Property(d => d.ExtraRoomNewPrice)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Discount>()
                .Property(d => d.OriginalExtraRoomPrice)
                .HasPrecision(18, 2);

            modelBuilder.Entity<CartItem>()
                .Property(c => c.Price)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Order>()
                .Property(o => o.TotalAmount)
                .HasPrecision(18, 2);

            modelBuilder.Entity<OrderItem>()
                .Property(oi => oi.Price)
                .HasPrecision(18, 2);

            modelBuilder.Entity<OrderItem>()
                .Property(oi => oi.ExtraRoomPrice)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Booking>()
                .Property(b => b.PricePaid)
                .HasPrecision(18, 2);

            // User unique constraints
            modelBuilder.Entity<User>()
                .HasIndex(u => u.Email)
                .IsUnique();

            modelBuilder.Entity<TripReview>()
    .HasIndex(r => new { r.UserId, r.TravelPackageId })
    .IsUnique();



        }
    }
}