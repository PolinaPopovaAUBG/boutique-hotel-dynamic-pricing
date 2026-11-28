using Microsoft.AspNetCore.Mvc;
using HotelReservationSystem.Data;
using HotelReservationSystem.Services;

namespace HotelReservationSystem.Controllers
{
    public class SearchController : Controller
    {
        private readonly AppDbContext _db;
        private readonly PricingService _pricing;


        //When controller is created, ASP.NET injects the database context and pricing service
        public SearchController(AppDbContext db, PricingService pricing)
        {
            _db = db;
            _pricing = pricing;
        }



        //Shows the search form to the guest: /Search
        public IActionResult Index()
        {
            return View();
        }

        private double CalculateOccupancyRate(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            //calculation of number of total rooms
            int totalRooms = _db.Rooms.Count(r => r.RoomTypeId == roomTypeId);
            if (totalRooms == 0)
                return 0; //prevent division by zero

            //occupancy rate is connected to overlapping bookings
            //to calculate hoe full the hotel is
            int bookedRooms = _db.Bookings
                .Where(b => b.RoomTypeId == roomTypeId &&
                          b.Status != "Cancelled" &&
                          b.CheckIn < checkOut &&
                          b.CheckOut > checkIn)
                .Select(b => b.Id)
                .Distinct()
                .Count();

            return (double)bookedRooms / totalRooms;
        }

        public IActionResult Results(DateTime checkIn, DateTime checkOut, int guests)
        {
            if (checkOut <= checkIn)
            {
                ViewBag.Error = "Check-in must go before check-out.";
                return View();
            }

            int nights = (checkOut - checkIn).Days;

            //Filter room types for the number of people
            var roomTypes = _db.RoomTypes
                .Where(rt => rt.Capacity >= guests)
                .ToList();

            //For each room type, calculated the live price
            var results = new List<(int Id, string Name, int Capacity, decimal Price)>();

            foreach (var rt in roomTypes)
            {
                //Calculate the occupancy rate for these dates
                double occupancyRate = CalculateOccupancyRate(rt.Id, checkIn, checkOut);

                int daysUntilCheckin = (checkIn - DateTime.Today).Days;
                if (daysUntilCheckin < 0) daysUntilCheckin = 0;

                // Calculate final price per night including the new values
                decimal pricePerNight = _pricing.CalculatePrice(
                    rt.BasePrice,
                    occupancyRate,
                    daysUntilCheckin,
                    checkIn,
                    nights);

                results.Add((rt.Id, rt.Name, rt.Capacity, pricePerNight));
            }

            ViewBag.CheckIn = checkIn;
            ViewBag.CheckOut = checkOut;
            ViewBag.Guests = guests;
            ViewBag.Nights = nights;

            
            return View(results);
        }
    }
    
   
    }
