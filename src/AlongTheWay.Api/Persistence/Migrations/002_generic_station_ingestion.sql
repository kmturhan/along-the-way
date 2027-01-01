CREATE TABLE station_ingestion_snapshots (
    source_id text NOT NULL,
    id uuid NOT NULL,
    fetched_at_utc timestamp with time zone NOT NULL,
    station_count integer NOT NULL CHECK (station_count >= 0),
    PRIMARY KEY (source_id, id)
);

CREATE INDEX ix_station_ingestion_snapshots_latest
    ON station_ingestion_snapshots (source_id, fetched_at_utc DESC, id DESC);

CREATE TABLE charging_stations (
    source_id text NOT NULL,
    external_id text NOT NULL,
    operator_name text NOT NULL,
    city text NULL,
    district text NULL,
    latitude numeric(10, 7) NOT NULL CHECK (latitude BETWEEN -90 AND 90),
    longitude numeric(10, 7) NOT NULL CHECK (longitude BETWEEN -180 AND 180),
    provider_name text NULL,
    display_name text NOT NULL,
    external_ids jsonb NOT NULL DEFAULT '{}'::jsonb,
    provider_metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
    latest_snapshot_id uuid NOT NULL,
    PRIMARY KEY (source_id, external_id),
    FOREIGN KEY (source_id, latest_snapshot_id)
        REFERENCES station_ingestion_snapshots (source_id, id)
);

CREATE INDEX ix_charging_stations_latest
    ON charging_stations (source_id, latest_snapshot_id);

INSERT INTO station_ingestion_snapshots (source_id, id, fetched_at_utc, station_count)
SELECT 'tesla', id, fetched_at_utc, station_count
FROM tesla_supercharger_snapshots
ON CONFLICT (source_id, id) DO NOTHING;

INSERT INTO charging_stations
    (source_id, external_id, operator_name, latitude, longitude, provider_name,
     display_name, external_ids, provider_metadata, latest_snapshot_id)
SELECT
    'tesla',
    station.provider_id,
    'Tesla',
    station.latitude,
    station.longitude,
    'Tesla Supercharger',
    station.name,
    jsonb_build_object('tesla_uuid', station.provider_id),
    jsonb_build_object('migrated_from', 'tesla_superchargers'),
    station.latest_snapshot_id
FROM tesla_superchargers AS station
ON CONFLICT (source_id, external_id) DO NOTHING;
