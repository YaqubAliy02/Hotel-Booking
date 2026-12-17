CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE TABLE rooms (
    number text PRIMARY KEY,
    type   text NOT NULL
);

CREATE TABLE reservations (
    id          text PRIMARY KEY, 
    guest_name  text NOT NULL,
    guest_email text NOT NULL,
    room        text NOT NULL,
    check_in    date NOT NULL,
    check_out   date NOT NULL,
    status      text NOT NULL CHECK (status IN ('Confirmed', 'Cancelled')),
    CHECK (check_out > check_in),

    CONSTRAINT reservations_no_overlap EXCLUDE USING gist (
        room WITH =,
        daterange(check_in, check_out, '[)') WITH &&
    ) WHERE (status = 'Confirmed')
);

INSERT INTO rooms (number, type) VALUES ('R7', 'Standard'), ('R8', 'Deluxe');

-- P09 Step 1: reservation ids come from here, not from counting the rows.
-- nextval never returns the same number twice, even to two transactions running at the same moment.
CREATE SEQUENCE reservation_ids START 101;

-- The running database needs it too, because init.sql only runs when the database is created.
-- Start it above the ids that already exist, so it never collides with them.
SELECT setval('reservation_ids', GREATEST(101, (SELECT count(*) FROM reservations) + 101), false);

-- P09 Step 5: one row per room for the Reservations module to lock.
-- Reservations owns this table, so the module boundary of L03 still holds: Reservations never
-- writes the rooms table, which belongs to Rooms.
CREATE TABLE room_booking_guard (
    room    text PRIMARY KEY,
    version integer NOT NULL DEFAULT 0
);

INSERT INTO room_booking_guard (room) VALUES ('R7'), ('R8');

CREATE TABLE idempotency_keys
(
    key text PRIMARY KEY,
    request_hash text NOT NULL,
    reservation_id text,
    created_at timestamptz NOT NULL DEFAULT now()
);