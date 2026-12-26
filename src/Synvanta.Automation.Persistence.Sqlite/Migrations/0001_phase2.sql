CREATE TABLE observations (
    ingest_sequence INTEGER PRIMARY KEY AUTOINCREMENT,
    observation_id TEXT NOT NULL UNIQUE,
    source TEXT NOT NULL,
    request_id TEXT NULL,
    action_id TEXT NULL,
    received_at TEXT NOT NULL,
    protocol_version TEXT NULL,
    remote_position_json TEXT NULL,
    raw_payload BLOB NOT NULL,
    raw_sha256 TEXT NOT NULL,
    normalizer_id TEXT NULL,
    normalizer_version INTEGER NULL,
    schema_json TEXT NULL,
    normalized_json TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('Applied', 'AppliedNoChange', 'Quarantined', 'InvalidNormalization')),
    conflict_json TEXT NULL,
    payload_content_type TEXT NOT NULL,
    CHECK (
        (status IN ('Quarantined', 'InvalidNormalization') AND conflict_json IS NOT NULL)
        OR (status IN ('Applied', 'AppliedNoChange') AND conflict_json IS NULL)
    )
);

CREATE INDEX ix_observations_status ON observations(status);

CREATE TRIGGER trg_observations_no_update BEFORE UPDATE ON observations
BEGIN
    SELECT RAISE(ABORT, 'observations are immutable');
END;

CREATE TRIGGER trg_observations_no_delete BEFORE DELETE ON observations
BEGIN
    SELECT RAISE(ABORT, 'observations are immutable');
END;

CREATE TABLE state_projections (
    scope_id TEXT PRIMARY KEY CHECK (scope_id = 'default'),
    revision INTEGER NOT NULL CHECK (revision >= 1),
    remote_position_json TEXT NULL,
    last_snapshot_id TEXT NULL,
    last_observation_id TEXT NULL,
    consistency TEXT NOT NULL CHECK (consistency IN ('Consistent', 'RecalibrationRequired')),
    game_state_json TEXT NULL,
    derived_state_json TEXT NULL,
    projection_sha256 TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    CHECK (
        (consistency = 'Consistent' AND game_state_json IS NOT NULL AND last_observation_id IS NOT NULL)
        OR (consistency = 'RecalibrationRequired' AND game_state_json IS NOT NULL)
    )
);

CREATE TABLE audit_events (
    sequence INTEGER PRIMARY KEY AUTOINCREMENT,
    occurred_at TEXT NOT NULL,
    event_type TEXT NOT NULL,
    actor TEXT NOT NULL,
    correlation_id TEXT NULL,
    observation_id TEXT NULL REFERENCES observations(observation_id),
    decision_id TEXT NULL,
    action_id TEXT NULL,
    payload_json TEXT NOT NULL
);

CREATE INDEX ix_audit_events_observation ON audit_events(observation_id);
CREATE INDEX ix_audit_events_type ON audit_events(event_type);

CREATE TRIGGER trg_audit_events_no_update BEFORE UPDATE ON audit_events
BEGIN
    SELECT RAISE(ABORT, 'audit_events are immutable and append-only');
END;

CREATE TRIGGER trg_audit_events_no_delete BEFORE DELETE ON audit_events
BEGIN
    SELECT RAISE(ABORT, 'audit_events are immutable and append-only');
END;

CREATE TABLE outbox_events (
    sequence INTEGER PRIMARY KEY AUTOINCREMENT,
    event_type TEXT NOT NULL,
    payload_json TEXT NOT NULL,
    created_at TEXT NOT NULL,
    dispatched_at TEXT NULL,
    attempts INTEGER NOT NULL DEFAULT 0 CHECK (attempts >= 0)
);

CREATE INDEX ix_outbox_events_pending ON outbox_events(dispatched_at) WHERE dispatched_at IS NULL;
