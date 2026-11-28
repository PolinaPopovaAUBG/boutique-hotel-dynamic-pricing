using HotelReservationSystem.Data;

namespace HotelReservationSystem.Services
{
    //One place for occupancy and availability, used by Search and Booking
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

        public double CalculateOccupancyRate(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            int totalRooms = CountRooms(roomTypeId);
            if (totalRooms == 0)
                return 0;

            return (double)CountBookedRooms(roomTypeId, checkIn, checkOut) / totalRooms;
        }

        public bool IsAvailable(int roomTypeId, DateTime checkIn, DateTime checkOut)
        {
            return CountBookedRooms(roomTypeId, checkIn, checkOut) < CountRooms(roomTypeId);
        }
    }
}

