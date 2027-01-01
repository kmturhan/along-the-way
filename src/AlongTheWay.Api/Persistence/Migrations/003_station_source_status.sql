CREATE TABLE station_source_status (
    source_id text PRIMARY KEY,
    state text NOT NULL,
    last_attempt_utc timestamp with time zone NULL,
    last_success_utc timestamp with time zone NULL,
    last_station_count integer NULL CHECK (last_station_count IS NULL OR last_station_count >= 0),
    last_error_type text NULL,
    last_http_status_code integer NULL
);

INSERT INTO station_source_status
    (source_id, state, last_attempt_utc, last_success_utc, last_station_count)
SELECT DISTINCT ON (source_id)
    source_id,
    'succeeded',
    fetched_at_utc,
    fetched_at_utc,
    station_count
FROM station_ingestion_snapshots
ORDER BY source_id, fetched_at_utc DESC, id DESC
ON CONFLICT (source_id) DO NOTHING;
