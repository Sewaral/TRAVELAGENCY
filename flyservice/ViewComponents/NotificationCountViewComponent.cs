using flyservice.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace flyservice.ViewComponents
{
    public class NotificationCountViewComponent : ViewComponent
    {
        private readonly ApplicationDbContext _context;

        public NotificationCountViewComponent(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            int? userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
                return View(0);

            var unreadCount = await _context.Notifications
                .CountAsync(n => n.UserId == userId.Value && !n.IsRead);

            return View(unreadCount);
        }
    }
}
