CREATE TABLE decisions (
    decision_id TEXT PRIMARY KEY,
    proposal_json TEXT NOT NULL,
    policy_id TEXT NOT NULL,
    policy_version INTEGER NOT NULL,
    deterministic_seed INTEGER NOT NULL,
    outcome TEXT NOT NULL CHECK (outcome IN ('AcceptedForAction', 'Rejected')),
    reasons_json TEXT NOT NULL,
    decided_at TEXT NOT NULL,
    action_id TEXT NULL
);

CREATE TRIGGER trg_decisions_no_update BEFORE UPDATE ON decisions
BEGIN
    SELECT RAISE(ABORT, 'decisions are immutable');
END;

CREATE TRIGGER trg_decisions_no_delete BEFORE DELETE ON decisions
BEGIN
    SELECT RAISE(ABORT, 'decisions are immutable');
END;

CREATE TABLE actions (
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
        (status IN ('Dispatched', 'AwaitingObservation', 'Verifying', 'Confirmed', 'Failed', 'Indeterminate', 'Cancelled')
            AND dispatch_attempt_count = 1 AND dispatch_time IS NOT NULL AND dispatch_intent_json IS NOT NULL)
        OR
        (status IN ('Proposed', 'Validating', 'Accepted', 'Rejected') AND dispatch_attempt_count = 0 AND dispatch_time IS NULL)
    )
);

CREATE UNIQUE INDEX ux_actions_one_active ON actions(active_marker);
CREATE INDEX ix_actions_final_status ON actions(final_status);

CREATE TRIGGER trg_actions_no_delete BEFORE DELETE ON actions
BEGIN
    SELECT RAISE(ABORT, 'actions are durable history');
END;

CREATE TABLE action_transitions (
    action_id TEXT NOT NULL REFERENCES actions(action_id),
    sequence INTEGER NOT NULL CHECK (sequence >= 1),
    from_status TEXT NOT NULL,
    to_status TEXT NOT NULL,
    occurred_at TEXT NOT NULL,
    reason_code TEXT NOT NULL,
    evidence_json TEXT NOT NULL,
    PRIMARY KEY (action_id, sequence)
);

CREATE TRIGGER trg_action_transitions_no_update BEFORE UPDATE ON action_transitions
BEGIN
    SELECT RAISE(ABORT, 'action transitions are append-only');
END;

CREATE TRIGGER trg_action_transitions_no_delete BEFORE DELETE ON action_transitions
BEGIN
    SELECT RAISE(ABORT, 'action transitions are append-only');
END;

CREATE TABLE action_evidence (
    action_id TEXT NOT NULL REFERENCES actions(action_id),
    observation_id TEXT NOT NULL REFERENCES observations(observation_id),
    linked_at TEXT NOT NULL,
    PRIMARY KEY (action_id, observation_id)
);

CREATE TRIGGER trg_action_evidence_no_update BEFORE UPDATE ON action_evidence
BEGIN
    SELECT RAISE(ABORT, 'action evidence is append-only');
END;

CREATE TRIGGER trg_action_evidence_no_delete BEFORE DELETE ON action_evidence
BEGIN
    SELECT RAISE(ABORT, 'action evidence is append-only');
END;

CREATE TABLE action_slot (
    slot_id INTEGER PRIMARY KEY CHECK (slot_id = 1),
    holder_action_id TEXT NULL REFERENCES actions(action_id)
);

INSERT INTO action_slot (slot_id, holder_action_id) VALUES (1, NULL);

CREATE TABLE dispatch_receipts (
    dispatch_receipt_id TEXT PRIMARY KEY,
    action_id TEXT NOT NULL UNIQUE REFERENCES actions(action_id),
    kind TEXT NOT NULL CHECK (kind IN ('Accepted', 'NotExecuted', 'Ambiguous')),
    reason_code TEXT NOT NULL,
    recorded_at TEXT NOT NULL
);

CREATE TRIGGER trg_dispatch_receipts_no_update BEFORE UPDATE ON dispatch_receipts
BEGIN
    SELECT RAISE(ABORT, 'dispatch receipts are immutable');
END;

CREATE TRIGGER trg_dispatch_receipts_no_delete BEFORE DELETE ON dispatch_receipts
BEGIN
    SELECT RAISE(ABORT, 'dispatch receipts are immutable');
END;

CREATE TABLE verification_records (
    verification_id TEXT PRIMARY KEY,
    action_id TEXT NOT NULL REFERENCES actions(action_id),
    verifier_id TEXT NOT NULL,
    verifier_version INTEGER NOT NULL,
    evaluated_at TEXT NOT NULL,
    result_json TEXT NOT NULL
);

CREATE INDEX ix_verification_records_action ON verification_records(action_id);

CREATE TRIGGER trg_verification_records_no_update BEFORE UPDATE ON verification_records
BEGIN
    SELECT RAISE(ABORT, 'verification records are append-only');
END;

CREATE TRIGGER trg_verification_records_no_delete BEFORE DELETE ON verification_records
BEGIN
    SELECT RAISE(ABORT, 'verification records are append-only');
END;

CREATE TABLE inbound_observations (
    inbound_sequence INTEGER PRIMARY KEY AUTOINCREMENT,
    inbound_id TEXT NOT NULL UNIQUE,
    action_id TEXT NULL REFERENCES actions(action_id),
    stored_at TEXT NOT NULL,
    envelope_json TEXT NOT NULL,
    consumed_observation_id TEXT NULL UNIQUE REFERENCES observations(observation_id),
    consumed_at TEXT NULL,
    CHECK ((consumed_observation_id IS NULL) = (consumed_at IS NULL))
);

CREATE INDEX ix_inbound_observations_pending ON inbound_observations(consumed_at, inbound_sequence);

CREATE TRIGGER trg_inbound_no_delete BEFORE DELETE ON inbound_observations
BEGIN
    SELECT RAISE(ABORT, 'inbound observations are durable history');
END;

CREATE TRIGGER trg_inbound_consume_once BEFORE UPDATE ON inbound_observations
WHEN OLD.consumed_at IS NOT NULL
    OR NEW.inbound_id <> OLD.inbound_id
    OR NEW.inbound_sequence <> OLD.inbound_sequence
    OR NEW.action_id IS NOT OLD.action_id
    OR NEW.stored_at <> OLD.stored_at
    OR NEW.envelope_json <> OLD.envelope_json
BEGIN
    SELECT RAISE(ABORT, 'inbound observations can only be consumed once and are otherwise immutable');
END;
