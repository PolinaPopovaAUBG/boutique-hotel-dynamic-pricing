using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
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

        private string? GetRole()
        {
            return HttpContext.Session.GetString("Role");
        }

        //returns the guest record of the logged-in user, or null
        private Guest? GetCurrentGuest()
        {
            var userId = HttpContext.Session.GetInt32("UserId");
            if (userId == null)
                return null;

            return _db.Guests.FirstOrDefault(g => g.UserId == userId);
        }

        //front desk booking: use the guest with this email, or create a new guest account
        private Guest? FindOrCreateGuest(string firstName, string lastName, string email, string? phone, out string? error)
        {
            error = null;

            var user = _db.Users.FirstOrDefault(u => u.Email == email);
            if (user != null)
            {
                var existingGuest = _db.Guests.FirstOrDefault(g => g.UserId == user.Id);
                if (existingGuest == null)
                    error = "This email belongs to a staff account. Please use the guest's own email.";
                return existingGuest;
            }

            //new guest: random password, the guest does not log in until he/she sets one
            var newUser = new User
            {
                Email = email,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString()),
                Role = "Guest"
            };
            var guest = new Guest
            {
                User = newUser,
                FirstName = firstName,
                LastName = lastName,
                Phone = phone
            };
            _db.Guests.Add(guest);
            return guest;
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
            double occupancyRate = (double)_occupancy.CalculateHotelOccupancy(checkIn, checkOut) / 100;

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

            //guests book for themselves, front desk books for a guest, admin does not book
            bool isFrontDesk = GetRole() == "FrontDesk";
            if (!isFrontDesk && (GetRole() != "Guest" || GetCurrentGuest() == null))
            {
                TempData["Error"] = "Only guests and Front Desk staff can make bookings.";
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
            ViewBag.IsFrontDesk = isFrontDesk;

            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Confirm(int roomTypeId, DateTime checkIn, DateTime checkOut,
            string? firstName, string? lastName, string? email, string? phone)
        {
            bool isFrontDesk = GetRole() == "FrontDesk";

            Guest? guest = null;
            if (!isFrontDesk)
            {
                guest = GetCurrentGuest();
                if (guest == null || GetRole() != "Guest")
                    return RedirectToAction("Login", "Account");
            }
            else if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) ||
                     string.IsNullOrWhiteSpace(email) || !new EmailAddressAttribute().IsValid(email))
            {
                TempData["Error"] = "Please enter the guest's first name, last name and a valid email.";
                return RedirectToAction("Create", new { roomTypeId, checkIn = checkIn.ToString("yyyy-MM-dd"), checkOut = checkOut.ToString("yyyy-MM-dd") });
            }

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

            //guest, booking and payment are saved together - if one fails, nothing is saved (NFR-04)

            using var transaction = _db.Database.BeginTransaction();
            try
            {
                if (isFrontDesk)
                {
                    guest = FindOrCreateGuest(firstName!.Trim(), lastName!.Trim(), email!.Trim(), phone, out string? guestError);
                    if (guest == null)
                    {
                        transaction.Rollback();
                        TempData["Error"] = guestError;
                        return RedirectToAction("Create", new { roomTypeId, checkIn = checkIn.ToString("yyyy-MM-dd"), checkOut = checkOut.ToString("yyyy-MM-dd") });
                    }
                }

                var booking = new Booking
                {
                    Guest = guest!,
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

                if (isFrontDesk)
                {
                    TempData["Message"] = $"Booking #{booking.Id} created for {guest!.FirstName} {guest.LastName} ({total:C}).";
                    return RedirectToAction("Index", "FrontDesk");
                }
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
