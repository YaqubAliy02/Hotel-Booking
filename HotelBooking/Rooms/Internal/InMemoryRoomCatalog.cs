namespace HotelBooking.Rooms.Internal;

public class InMemoryRoomCatalog(IReadOnlyList<Room> rooms) : IRoomCatalog
{
    public IReadOnlyList<Room> All() => rooms;
}
