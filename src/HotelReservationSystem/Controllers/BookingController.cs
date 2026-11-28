using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using HotelReservationSystem.Data;
using HotelReservationSystem.Services;
using HotelReservationSystem.Models;

namespace HotelReservationSystem.Controllers
{
    public class BookingController : Controller
    {
        private readonly AppDbContext _db;
        private readonly PricingService _pricing;
        private readonly OccupancyService _occupancy;

        //full refund only if cancelled at least this many days before check-in
        private const int FreeCancellationDays = 7;

        public BookingController(AppDbContext db, PricingService pricing, OccupancyService occupancy)
        {
            _db = db;
            _pricing = pricing;
            _occupancy = occupancy;
        }

        //returns the guest record of the logged-in user, or null
        private Guest? GetCurrentGuest()
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
                return null;

            return _db.Guests.FirstOrDefault(g => g.UserId == userId);
        }

        //checks the dates and availability, returns an error message or null
        private string? ValidateBooking(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            if (checkIn.Date < DateTime.Today)
                return "Check-in date cannot be in the past.";
            if (checkOut <= checkIn)
                return "Check-out date must be after the check-in date.";
            if (!_occupancy.IsAvailable(roomTypeId, checkIn, checkOut))
                return "Sorry, this room type is no longer available for these dates.";
            return null;
        }

        //the same price calculation is used on the summary page and when confirming
        private decimal CalculatePricePerNight(RoomType roomType, DateTime checkIn, DateTime checkOut)
        {
            int nights = (checkOut - checkIn).Days;
            int daysUntilCheckin = (checkIn - DateTime.Today).Days;
            double occupancyRate = _occupancy.CalculateOccupancyRate(roomType.Id, checkIn, checkOut);

            return _pricing.CalculatePrice(roomType.BasePrice, occupancyRate, daysUntilCheckin, checkIn, nights);
        }

        public IActionResult Create(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            //redirect to login if not authenticated
            var userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
            {
                //remember where the user wanted to go
                string returnUrl = $"/Booking/Create?roomTypeId={roomTypeId}&checkIn={checkIn:yyyy-MM-dd}&checkOut={checkOut:yyyy-MM-dd}";
                HttpContext.Session.SetString("ReturnUrl", returnUrl);
                return RedirectToAction("Login", "Account");
            }

            if (GetCurrentGuest() == null)
            {
                TempData["Error"] = "Only guest accounts can make bookings.";
                return RedirectToAction("Index", "Search");
            }

            var roomType = _db.RoomTypes.FirstOrDefault(rt => rt.Id == roomTypeId);
            if (roomType == null)
                return NotFound();

            string? error = ValidateBooking(roomTypeId, checkIn, checkOut);
            if (error != null)
            {
                TempData["Error"] = error;
                return RedirectToAction("Index", "Search");
            }

            ViewBag.RoomType = roomType;
            ViewBag.CheckIn = checkIn;
            ViewBag.CheckOut = checkOut;
            ViewBag.Nights = (checkOut - checkIn).Days;
            ViewBag.FinalPrice = CalculatePricePerNight(roomType, checkIn, checkOut);

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Confirm(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            var guest = GetCurrentGuest();
            if (guest == null)
                return RedirectToAction("Login", "Account");

            var roomType = _db.RoomTypes.FirstOrDefault(rt => rt.Id == roomTypeId);
            if (roomType == null)
                return NotFound();

            //check again - another guest could have taken the last room
            string? error = ValidateBooking(roomTypeId, checkIn, checkOut);
            if (error != null)
            {
                TempData["Error"] = error;
                return RedirectToAction("Index", "Search");
            }

            int nights = (checkOut - checkIn).Days;
            decimal total = CalculatePricePerNight(roomType, checkIn, checkOut) * nights;

            //booking and payment are saved together - if one fails, nothing is saved (NFR-04)
            using var transaction = _db.Database.BeginTransaction();
            try
            {
                var booking = new Booking
                {
                    GuestId = guest.Id,
                    RoomTypeId = roomTypeId,
                    CheckIn = checkIn,
                    CheckOut = checkOut,
                    BasePriceAtBooking = roomType.BasePrice,
                    FinalPrice = total,
                    PriceLocked = true,
                    Status = "Confirmed"
                };
                _db.Bookings.Add(booking);
                _db.SaveChanges();

                var payment = new Payment
                {
                    BookingId = booking.Id,
                    Amount = total,
                    Status = "Completed",
                    PaidAt = DateTime.UtcNow
                };
                _db.Payments.Add(payment);
                _db.SaveChanges();

                transaction.Commit();
                return RedirectToAction("Success", new { id = booking.Id });
            }
            catch (Exception)
            {
                transaction.Rollback();
                TempData["Error"] = "The payment could not be processed. No booking was created.";
                return RedirectToAction("Index", "Search");
            }
        }

        public IActionResult Success(int id)
        {
            var guest = GetCurrentGuest();
            if (guest == null)
                return RedirectToAction("Login", "Account");

            //a guest can only open his/her own booking
            var booking = _db.Bookings.FirstOrDefault(b => b.Id == id && b.GuestId == guest.Id);
            if (booking == null)
                return NotFound();

            return View(booking);
        }

        public IActionResult MyBookings()
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
                return RedirectToAction("Login", "Account");

            var guest = GetCurrentGuest();
            if (guest == null)
                return RedirectToAction("Index", "Home");

            //get all bookings for this guest, newest first
            var bookings = _db.Bookings
                .Include(b => b.RoomType)
                .Where(b => b.GuestId == guest.Id)
                .OrderByDescending(b => b.CheckIn)
                .ToList();

            ViewBag.FreeCancellationDays = FreeCancellationDays;
            return View(bookings);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Cancel(int id)
        {
            var guest = GetCurrentGuest();
            if (guest == null)
                return RedirectToAction("Login", "Account");

            var booking = _db.Bookings
                .Include(b => b.Payments)
                .FirstOrDefault(b => b.Id == id && b.GuestId == guest.Id);
            if (booking == null)
                return NotFound();

            if (booking.Status != "Confirmed")
            {
                TempData["Error"] = "Only confirmed bookings can be cancelled.";
                return RedirectToAction("MyBookings");
            }

            booking.Status = "Cancelled";
            int daysBeforeCheckIn = (booking.CheckIn.Date - DateTime.Today).Days;

            if (daysBeforeCheckIn >= FreeCancellationDays)
            {
                //cancellation policy: full refund
                foreach (var payment in booking.Payments.Where(p => p.Status == "Completed"))
                {
                    payment.RefundAmount = payment.Amount;
                    payment.RefundStatus = "Approved";
                    payment.Status = "Refunded";
                }
                TempData["Message"] = "Booking cancelled. Your payment will be fully refunded.";
            }
            else
            {
                TempData["Message"] = $"Booking cancelled. Cancellations less than {FreeCancellationDays} days before check-in are non-refundable.";
            }

            _db.SaveChanges();
            return RedirectToAction("MyBookings");
        }
    }
}

