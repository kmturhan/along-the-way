CREATE TABLE tesla_supercharger_snapshots (
    id uuid PRIMARY KEY,
    fetched_at_utc timestamp with time zone NOT NULL,
    station_count integer NOT NULL CHECK (station_count >= 0)
);

CREATE INDEX ix_tesla_supercharger_snapshots_fetched_at
    ON tesla_supercharger_snapshots (fetched_at_utc DESC);

CREATE TABLE tesla_superchargers (
    provider_id text PRIMARY KEY,
    name text NOT NULL,
    address text NULL,
    latitude numeric(9, 6) NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude numeric(9, 6) NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    latest_snapshot_id uuid NOT NULL REFERENCES tesla_supercharger_snapshots (id)
);

CREATE INDEX ix_tesla_superchargers_latest_snapshot
    ON tesla_superchargers (latest_snapshot_id);
