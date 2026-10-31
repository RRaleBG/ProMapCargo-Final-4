-- EES / Schengen 90-180 day count per driver (idempotent, adds only).

-- Who drove: the phone that sends the position belongs to a driver (NULL for older rows).
ALTER TABLE IF EXISTS vehicle_position_events ADD COLUMN IF NOT EXISTS driver_id uuid;
CREATE INDEX IF NOT EXISTS ix_vehicle_position_events_driver_time
    ON vehicle_position_events (driver_id, "timestamp") WHERE driver_id IS NOT NULL;

-- One row per driver, day (Europe/Belgrade) and country seen by GPS; first/last fix of the day
-- tell where a day without any fix (phone off over the weekend) began and ended.
CREATE TABLE IF NOT EXISTS driver_country_days (
    driver_id     uuid        NOT NULL,
    day           date        NOT NULL,
    country_code  text        NOT NULL,
    first_seen_at timestamptz NOT NULL,
    last_seen_at  timestamptz NOT NULL,
    PRIMARY KEY (driver_id, day, country_code)
);

-- Stays entered by hand: before the app was used, or travelling without the phone.
CREATE TABLE IF NOT EXISTS ees_manual_stays (
    id          uuid        PRIMARY KEY,
    company_id  uuid        NOT NULL,
    driver_id   uuid        NOT NULL,
    entered_on  date        NOT NULL,
    exited_on   date,
    note        text        NOT NULL DEFAULT '',
    created_by  uuid,
    created_at  timestamptz NOT NULL DEFAULT now(),
    CHECK (exited_on IS NULL OR exited_on >= entered_on)
);
CREATE INDEX IF NOT EXISTS ix_ees_manual_stays_driver ON ees_manual_stays (driver_id, entered_on);
