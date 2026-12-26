CREATE TABLE state_checkpoints (
    checkpoint_id TEXT PRIMARY KEY,
    revision INTEGER NOT NULL CHECK (revision >= 1),
    through_ingest_sequence INTEGER NOT NULL CHECK (through_ingest_sequence >= 0),
    projection_json TEXT NOT NULL,
    content_sha256 TEXT NOT NULL,
    created_at TEXT NOT NULL,
    reason TEXT NOT NULL
);
CREATE TRIGGER trg_state_checkpoints_no_update BEFORE UPDATE ON state_checkpoints
BEGIN
    SELECT RAISE(ABORT, 'state checkpoints are append-only');
END;
CREATE TRIGGER trg_state_checkpoints_no_delete BEFORE DELETE ON state_checkpoints
BEGIN
    SELECT RAISE(ABORT, 'state checkpoints are append-only');
END;

CREATE TABLE recovery_runs (
    run_id TEXT PRIMARY KEY,
    started_at TEXT NOT NULL,
    completed_at TEXT NULL,
    outcome TEXT NOT NULL,
    phases_json TEXT NOT NULL
);
CREATE TRIGGER trg_recovery_runs_no_delete BEFORE DELETE ON recovery_runs
BEGIN
    SELECT RAISE(ABORT, 'recovery runs are durable history');
END;

CREATE TABLE schedules (
    schedule_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    kind TEXT NOT NULL CHECK (kind IN ('OneShot', 'FixedInterval', 'ConditionWatch')),
    created_at TEXT NOT NULL,
    run_at TEXT NULL,
    interval_ticks INTEGER NULL CHECK (interval_ticks IS NULL OR interval_ticks > 0),
    condition_json TEXT NULL,
    enabled INTEGER NOT NULL CHECK (enabled IN (0, 1)),
    state TEXT NOT NULL CHECK (state IN ('Active', 'Paused', 'Completed', 'Cancelled')),
    armed INTEGER NOT NULL CHECK (armed IN (0, 1)),
    next_due_at TEXT NULL,
    row_version INTEGER NOT NULL CHECK (row_version >= 1),
    evaluation_watermark_sequence INTEGER NOT NULL DEFAULT 0 CHECK (evaluation_watermark_sequence >= 0)
);
CREATE TRIGGER trg_schedules_no_delete BEFORE DELETE ON schedules
BEGIN
    SELECT RAISE(ABORT, 'schedules are durable history');
END;

CREATE TABLE schedule_occurrences (
    occurrence_id TEXT PRIMARY KEY,
    schedule_id TEXT NOT NULL REFERENCES schedules(schedule_id),
    scheduled_for TEXT NOT NULL,
    watermark_ingest_sequence INTEGER NOT NULL CHECK (watermark_ingest_sequence >= 0),
    status TEXT NOT NULL CHECK (status IN ('Claimed', 'Completed', 'Skipped', 'Expired')),
    claimed_at TEXT NOT NULL,
    resolved_at TEXT NULL,
    reason_code TEXT NULL,
    refresh_observation_id TEXT NULL REFERENCES observations(observation_id),
    decision_ids_json TEXT NOT NULL,
    UNIQUE (schedule_id, scheduled_for)
);
CREATE TRIGGER trg_schedule_occurrences_no_delete BEFORE DELETE ON schedule_occurrences
BEGIN
    SELECT RAISE(ABORT, 'schedule occurrences are durable history');
END;