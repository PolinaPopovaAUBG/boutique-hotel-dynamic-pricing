using HotelReservationSystem.Data;
using HotelReservationSystem.Models;

namespace HotelReservationSystem.Services
{
    //One place for occupancy and availability, used by Search, Booking, Front Desk and Admin
    public class OccupancyService
    {
        private readonly AppDbContext _db;

        public OccupancyService(AppDbContext db)
        {
            _db = db;
        }

        //total number of rooms of this type
        public int CountRooms(int roomTypeId)
        {
            return _db.Rooms.Count(r => r.RoomTypeId == roomTypeId);
        }

        //bookings of this type that overlap the requested dates
        public int CountBookedRooms(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            return _db.Bookings.Count(b => b.RoomTypeId == roomTypeId &&
                                           b.Status != "Cancelled" &&
                                           b.CheckIn < checkOut &&
                                           b.CheckOut > checkIn);
        }

        //occupancy of one room type - used by the pricing algorithm
       

        public bool IsAvailable(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            return CountBookedRooms(roomTypeId, checkIn, checkOut) < CountRooms(roomTypeId);
        }

        //room nights sold in the whole hotel between "from" and "to"
        //example: a 3-night booking inside the period counts as 3
        public int CountRoomNightsSold(DateTime from, DateTime to)
        {
            var bookings = _db.Bookings
                .Where(b => b.Status != "Cancelled" && b.CheckIn < to && b.CheckOut > from)
                .ToList();

            int nights = 0;
            foreach (var b in bookings)
            {
                //only count the nights that fall inside the period
                DateTime start = b.CheckIn > from ? b.CheckIn : from;
                DateTime end = b.CheckOut < to ? b.CheckOut : to;
                nights += (end.Date - start.Date).Days;
            }
            return nights;
        }

        //hotel occupancy in % = room nights sold / room nights available
        public decimal CalculateHotelOccupancy(DateTime from, DateTime to)
        {
            int roomNightsAvailable = _db.Rooms.Count() * (to.Date - from.Date).Days;
            if (roomNightsAvailable == 0)
                return 0;

            return Math.Round(CountRoomNightsSold(from, to) * 100m / roomNightsAvailable, 1);
        }
        
    }
}

