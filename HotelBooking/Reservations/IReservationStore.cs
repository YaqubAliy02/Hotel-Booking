using HotelBooking.Rooms;
using System;
using System.Collections.Generic;
using System.Text;

namespace HotelBooking.Reservations;

public interface IReservationStore
{
    int Count { get; }
    bool HasOverlap(Room room, DateRange stay);
    void Save(Reservation reservation);
    Reservation? Find(string id);
    int CountConfirmed(Room room, DateRange stay);
}
