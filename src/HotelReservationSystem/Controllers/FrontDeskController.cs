using Microsoft.AspNetCore.Mvc;
using HotelReservationSystem.Data;
using HotelReservationSystem.Models;
using Microsoft.EntityFrameworkCore;
using HotelReservationSystem.Services;

namespace HotelReservationSystem.Controllers
{
    public class FrontDeskController : Controller
    {
        private readonly AppDbContext _db;
        private readonly OccupancyService _occupancy;

        public FrontDeskController(AppDbContext db, OccupancyService occupancy)
        {
            _db = db;
            _occupancy = occupancy;
        }

        //only Front Desk staff - the Administrator has his/her own pages
        private bool IsFrontDeskLoggedIn()
        {
            return HttpContext.Session.GetString("Role") == "FrontDesk";
        }

        //get: front desk
        public IActionResult Index()
        {
            if (!IsFrontDeskLoggedIn())
                return RedirectToAction("Login", "Account");

            var today = DateTime.Today;

            //arrivals: if check-in is today, status is confirmed
            var arrivals = _db.Bookings
                .Include(b => b.Guest)
                .Where(b => b.CheckIn.Date == today && b.Status == "Confirmed")
                .ToList();

            //stayovers - checked-in reservations
            var inHouse = _db.Bookings
                .Include(b => b.Guest)
                .Include(b => b.AssignedRoom)
                .Where(b => b.CheckOut.Date > today && b.Status == "CheckedIn")
                .ToList();

            //departures: if check-out is today or overdue, status is checked-in
            var departures = _db.Bookings
                .Include(b => b.Guest)
                .Include(b => b.AssignedRoom)
                .Where(b => b.CheckOut.Date <= today && b.Status == "CheckedIn")
                .ToList();

            ViewBag.Arrivals = arrivals;
            ViewBag.InHouse = inHouse;
            ViewBag.Departures = departures;

            //tonight's occupancy for the whole hotel
            ViewBag.RoomsSoldTonight = _occupancy.CountRoomNightsSold(today, today.AddDays(1));
            ViewBag.TotalRooms = _db.Rooms.Count();
            ViewBag.OccupancyTonight = _occupancy.CalculateHotelOccupancy(today, today.AddDays(1));

            return View();
        }

        //get: /frontdesk/checkin/{id}
        public IActionResult CheckIn(int id)
        {
            if (!IsFrontDeskLoggedIn())
                return RedirectToAction("Login", "Account");

            var booking = _db.Bookings.Include(b => b.Guest).FirstOrDefault(b => b.Id == id);
            if (booking == null)
                return NotFound();

            //clean, free rooms of the same room type
            var availableRooms = _db.Rooms
                .Where(r => r.RoomTypeId == booking.RoomTypeId && r.Status == "Available")
                .ToList();

            ViewBag.Booking = booking;
            ViewBag.RoomTypeName = _db.RoomTypes
                .Where(rt => rt.Id == booking.RoomTypeId)
                .Select(rt => rt.Name)
                .FirstOrDefault();
            ViewBag.AvailableRooms = availableRooms;

            return View();
        }

        //post: /frontdesk/checkin/{id}
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult CheckIn(int id, int selectedRoomId)
        {
            if (!IsFrontDeskLoggedIn())
                return RedirectToAction("Login", "Account");

            var booking = _db.Bookings.FirstOrDefault(b => b.Id == id);
            if (booking == null)
                return NotFound();

            if (booking.Status != "Confirmed")
            {
                TempData["Error"] = "Only confirmed bookings can be checked in.";
                return RedirectToAction("Index");
            }

            //the room must be free and of the booked room type
            var room = _db.Rooms.FirstOrDefault(r => r.Id == selectedRoomId);
            if (room == null || room.RoomTypeId != booking.RoomTypeId || room.Status != "Available")
            {
                TempData["Error"] = "This room cannot be assigned. Please choose another room.";
                return RedirectToAction("CheckIn", new { id });
            }

            //assign room and mark booking as checked-in
            booking.AssignedRoomId = room.Id;
            booking.Status = "CheckedIn";
            room.Status = "Occupied";

            _db.SaveChanges();

            TempData["Message"] = $"Booking #{booking.Id} checked in to room {room.RoomNumber}.";
            return RedirectToAction("Index");
        }

        //post: /frontdesk/checkout/{id}
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult CheckOut(int id)
        {
            if (!IsFrontDeskLoggedIn())
                return RedirectToAction("Login", "Account");

            var booking = _db.Bookings.FirstOrDefault(b => b.Id == id);
            if (booking == null)
                return NotFound();

            if (booking.Status != "CheckedIn")
            {
                TempData["Error"] = "Only checked-in bookings can be checked out.";
                return RedirectToAction("Index");
            }

            booking.Status = "CheckedOut";

            //mark room as dirty, so housekeeping cleans it
            if (booking.AssignedRoomId != null)
            {
                var room = _db.Rooms.FirstOrDefault(r => r.Id == booking.AssignedRoomId);
                if (room != null)
                    room.Status = "Dirty";
            }

            _db.SaveChanges();

            TempData["Message"] = $"Booking #{booking.Id} checked out. The room is marked as Dirty.";
            return RedirectToAction("Index");
        }

        //get: /frontdesk/rooms - room status for housekeeping
        public IActionResult Rooms()
        {
            if (!IsFrontDeskLoggedIn())
                return RedirectToAction("Login", "Account");

            var rooms = _db.Rooms
                .Include(r => r.RoomType)
                .OrderBy(r => r.RoomNumber)
                .ToList();

            return View(rooms);
        }

        //post: /frontdesk/markclean/{id}
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult MarkClean(int id)
        {
            if (!IsFrontDeskLoggedIn())
                return RedirectToAction("Login", "Account");

            var room = _db.Rooms.FirstOrDefault(r => r.Id == id);
            if (room == null)
                return NotFound();

            //only a dirty room can be marked as clean
            if (room.Status != "Dirty")
            {
                TempData["Error"] = $"Room {room.RoomNumber} is not dirty.";
                return RedirectToAction("Rooms");
            }

            room.Status = "Available";
            _db.SaveChanges();

            TempData["Message"] = $"Room {room.RoomNumber} is clean and available.";
            return RedirectToAction("Rooms");
        }
    }
}
