using Microsoft.AspNetCore.Mvc;
using HotelReservationSystem.Data;
using HotelReservationSystem.Services;

namespace HotelReservationSystem.Controllers
{
    public class SearchController : Controller
    {
        private readonly AppDbContext _db;
        private readonly PricingService _pricing;
        private readonly OccupancyService _occupancy;

        public SearchController(AppDbContext db, PricingService pricing, OccupancyService occupancy)
        {
            _db = db;
            _pricing = pricing;
            _occupancy = occupancy;
        }

        //Shows the search form to the guest: /Search
        public IActionResult Index()
        {
            return View();
        }

        public IActionResult Results(DateTime checkIn, DateTime checkOut, int guests)
        {
            var results = new List<(int Id, string Name, int Capacity, decimal Price)>();

            ViewBag.CheckIn = checkIn;
            ViewBag.CheckOut = checkOut;
            ViewBag.Guests = guests;
            ViewBag.Nights = 0;

            //validate the input before searching

            if (checkIn.Date < DateTime.Today)
            {
                ViewBag.Error = "Check-in date cannot be in the past.";
                return View(results);
            }
            if (checkOut <= checkIn)
            {
                ViewBag.Error = "Check-out date must be after the check-in date.";
                return View(results);
            }
            if (guests < 1)
            {
                ViewBag.Error = "Number of guests must be at least 1.";
                return View(results);
            }

            int nights = (checkOut - checkIn).Days;
            int daysUntilCheckin = (checkIn - DateTime.Today).Days;
            ViewBag.Nights = nights;

            //Filter room types for the number of people


            var roomTypes = _db.RoomTypes
                .Where(rt => rt.Capacity >= guests)
                .ToList();

            //occupancy of the whole hotel for the requested nights
            double occupancyRate = (double)_occupancy.CalculateHotelOccupancy(checkIn, checkOut) / 100;

            foreach (var rt in roomTypes)
            {
                //skip room types that are fully booked for these dates

                if (!_occupancy.IsAvailable(rt.Id, checkIn, checkOut))
                    continue;

               
                decimal pricePerNight = _pricing.CalculatePrice(
                    rt.BasePrice,
                    occupancyRate,
                    daysUntilCheckin,
                    checkIn,
                    nights);

                results.Add((rt.Id, rt.Name, rt.Capacity, pricePerNight));
            }

            return View(results);



        }
    }
}
