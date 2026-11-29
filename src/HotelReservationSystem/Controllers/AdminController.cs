using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HotelReservationSystem.Data;
using HotelReservationSystem.Models;
using System.Globalization;
using System.Text;

namespace HotelReservationSystem.Controllers
{
    public class AdminController : Controller
    {
        private readonly AppDbContext _db;

        public AdminController(AppDbContext db)
        {
            _db = db;
        }

        //only allow admin
        private bool IsAdminLoggedIn()
        {
            return HttpContext.Session.GetString("Role") == "Admin";
        }

        //every sensitive admin action is saved in the AuditLogs table
        private void AddAuditLog(string action, string entity, int entityId, string oldValue, string newValue)
        {
            _db.AuditLogs.Add(new AuditLog
            {
                UserId = HttpContext.Session.GetInt32("UserId") ?? 0,
                Action = action,
                Entity = entity,
                EntityId = entityId,
                OldValue = oldValue,
                NewValue = newValue,
                Timestamp = DateTime.UtcNow
            });
        }

        //numbers in CSV always use a dot, whatever the computer's language is
        private static string Csv(decimal value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        //get/admin
        public IActionResult Index()
        {
            if (!IsAdminLoggedIn())
                return RedirectToAction("Login", "Account");

            //net revenue = payments minus refunds
            var totalRevenue = _db.Payments
                .Where(p => p.Status == "Completed" || p.Status == "Refunded")
                .Sum(p => p.Amount - p.RefundAmount);

            //recent bookings displayed
            var recentBookings = _db.Bookings
                .Include(b => b.Guest)
                .OrderByDescending(b => b.CreatedAt)
                .Take(10)
                .ToList();

            ViewBag.TotalRevenue = totalRevenue;
            ViewBag.RecentBookings = recentBookings;

            return View();
        }

        //get/admin/exportrevenue
        public IActionResult ExportRevenue()
        {
            if (!IsAdminLoggedIn())
                return RedirectToAction("Login", "Account");

            //get all payments to export
            var payments = _db.Payments.OrderByDescending(p => p.PaidAt).ToList();

            //build the csv string
            var csv = new StringBuilder();
            csv.AppendLine("PaymentID,BookingID,Amount,RefundAmount,NetAmount,Status,PaidAt");

            foreach (var p in payments)
            {
                csv.AppendLine($"{p.Id},{p.BookingId},{Csv(p.Amount)},{Csv(p.RefundAmount)},{Csv(p.Amount - p.RefundAmount)},{p.Status},{p.PaidAt:yyyy-MM-dd HH:mm}");
            }

            //return as a downloadable file
            var bytes = Encoding.UTF8.GetBytes(csv.ToString());
            return File(bytes, "text/csv", "Hotel_Revenue_Report.csv");
        }

        //get/admin/pricingbreakdown
        public IActionResult PricingBreakdown()
        {
            if (!IsAdminLoggedIn())
                return RedirectToAction("Login", "Account");

            //get room types to show their base prices
            ViewBag.RoomTypes = _db.RoomTypes.ToList();

            return View();
        }

        //get/admin/roomprices
        public IActionResult RoomPrices()
        {
            if (!IsAdminLoggedIn())
                return RedirectToAction("Login", "Account");

            var roomTypes = _db.RoomTypes.OrderBy(rt => rt.BasePrice).ToList();
            return View(roomTypes);
        }

        //post/admin/updatebaseprice
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult UpdateBasePrice(int id, decimal newPrice)
        {
            if (!IsAdminLoggedIn())
                return RedirectToAction("Login", "Account");

            var roomType = _db.RoomTypes.FirstOrDefault(rt => rt.Id == id);
            if (roomType == null)
                return NotFound();

            if (newPrice <= 0 || newPrice > 10000)
            {
                TempData["Error"] = "The base price must be between $1 and $10,000.";
                return RedirectToAction("RoomPrices");
            }

            decimal oldPrice = roomType.BasePrice;
            roomType.BasePrice = newPrice;
            AddAuditLog("BasePriceChanged", "RoomType", roomType.Id, Csv(oldPrice), Csv(newPrice));

            //price change and audit log are saved together
            _db.SaveChanges();

            TempData["Message"] = $"{roomType.Name}: base price changed from {oldPrice:C} to {newPrice:C}. Existing bookings keep their locked price.";
            return RedirectToAction("RoomPrices");
        }

        //get/admin/auditlog
        public IActionResult AuditLog()
        {
            if (!IsAdminLoggedIn())
                return RedirectToAction("Login", "Account");

            var logs = _db.AuditLogs
                .Include(a => a.User)
                .OrderByDescending(a => a.Timestamp)
                .Take(50)
                .ToList();

            return View(logs);
        }
    }
}
