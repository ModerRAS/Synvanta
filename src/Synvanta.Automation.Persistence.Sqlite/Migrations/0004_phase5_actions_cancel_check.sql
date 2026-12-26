-- Phase 5: Cancelled is legal both before dispatch (proposed/validating/accepted with no dispatch
-- proof) and after dispatch (dispatched/verifying with dispatch proof). The Phase 3 CHECK incorrectly
-- forced every Cancelled row to carry dispatch fields, making RecoveryPreDispatchCancelled impossible.
-- Keep all other invariants: one active action, immutable terminal status, and the partial dispatch proof.
PRAGMA foreign_keys = OFF;

CREATE TABLE actions_v4 (
    action_id TEXT PRIMARY KEY,
    decision_id TEXT NOT NULL UNIQUE REFERENCES decisions(decision_id),
    action_type TEXT NOT NULL,
    parameters_json TEXT NOT NULL,
    based_on_observation_id TEXT NOT NULL REFERENCES observations(observation_id),
    based_on_revision INTEGER NOT NULL CHECK (based_on_revision >= 1),
    preconditions_json TEXT NOT NULL,
    expected_effects_json TEXT NOT NULL,
    baseline_json TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN (
        'Proposed', 'Validating', 'Accepted', 'Dispatched', 'AwaitingObservation', 'Verifying',
        'Confirmed', 'Rejected', 'Failed', 'Cancelled', 'Indeterminate')),
    final_status TEXT NULL CHECK (final_status IS NULL OR final_status IN ('Confirmed', 'Rejected', 'Failed', 'Cancelled')),
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL,
    dispatch_time TEXT NULL,
    verification_deadline TEXT NULL,
    dispatch_attempt_count INTEGER NOT NULL DEFAULT 0 CHECK (dispatch_attempt_count BETWEEN 0 AND 1),
    latest_verification_id TEXT NULL,
    dispatch_intent_json TEXT NULL,
    row_version INTEGER NOT NULL CHECK (row_version >= 1),
    active_marker INTEGER GENERATED ALWAYS AS (CASE WHEN final_status IS NULL THEN 1 ELSE NULL END) STORED,
    CHECK ((final_status IS NULL) = (status NOT IN ('Confirmed', 'Rejected', 'Failed', 'Cancelled'))),
    CHECK (final_status IS NULL OR final_status = status),
    CHECK (
        (status IN ('Dispatched', 'AwaitingObservation', 'Verifying', 'Confirmed', 'Failed', 'Indeterminate')
            AND dispatch_attempt_count = 1 AND dispatch_time IS NOT NULL AND dispatch_intent_json IS NOT NULL)
        OR
        (status IN ('Proposed', 'Validating', 'Accepted', 'Rejected')
            AND dispatch_attempt_count = 0 AND dispatch_time IS NULL AND dispatch_intent_json IS NULL)
        OR
        (status = 'Cancelled'
            AND ((dispatch_attempt_count = 0 AND dispatch_time IS NULL AND dispatch_intent_json IS NULL)
                OR (dispatch_attempt_count = 1 AND dispatch_time IS NOT NULL AND dispatch_intent_json IS NOT NULL)))
    )
);

INSERT INTO actions_v4 (
    action_id, decision_id, action_type, parameters_json, based_on_observation_id, based_on_revision,
    preconditions_json, expected_effects_json, baseline_json, status, final_status, created_at, updated_at,
    dispatch_time, verification_deadline, dispatch_attempt_count, latest_verification_id,
    dispatch_intent_json, row_version
)
SELECT
    action_id, decision_id, action_type, parameters_json, based_on_observation_id, based_on_revision,
    preconditions_json, expected_effects_json, baseline_json, status, final_status, created_at, updated_at,
    dispatch_time, verification_deadline, dispatch_attempt_count, latest_verification_id,
    dispatch_intent_json, row_version
FROM actions;

DROP TABLE actions;
ALTER TABLE actions_v4 RENAME TO actions;

CREATE UNIQUE INDEX ux_actions_one_active ON actions(active_marker);
CREATE INDEX ix_actions_final_status ON actions(final_status);
CREATE TRIGGER trg_actions_no_delete BEFORE DELETE ON actions
BEGIN
    SELECT RAISE(ABORT, 'actions are append-only; use lifecycle status transitions');
END;

PRAGMA foreign_keys = ON;
