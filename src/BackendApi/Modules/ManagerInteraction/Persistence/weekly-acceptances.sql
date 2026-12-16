BEGIN;
CREATE TABLE IF NOT EXISTS decision_follow_up.weekly_acceptances (
    job_id text PRIMARY KEY,
    manager_id text NOT NULL,
    organization_version text NOT NULL,
    snapshot_id text NOT NULL,
    conversation_id text NOT NULL,
    acceptance text NOT NULL,
    owner_id text NOT NULL,
    decision_day date NOT NULL,
    proposed_due date NOT NULL,
    registered_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    reviewed_at timestamptz
);
ALTER TABLE decision_follow_up.weekly_acceptances ADD COLUMN IF NOT EXISTS confirmed_at timestamptz;
REVOKE UPDATE (reviewed_at) ON decision_follow_up.weekly_acceptances FROM orgpilot_api;
GRANT SELECT, INSERT ON decision_follow_up.weekly_acceptances TO orgpilot_api;
ALTER TABLE decision_follow_up.weekly_acceptances
    ADD COLUMN IF NOT EXISTS assignment_id uuid UNIQUE,
    ADD COLUMN IF NOT EXISTS started_at timestamptz;
GRANT UPDATE (started_at) ON decision_follow_up.weekly_acceptances TO orgpilot_api;
ALTER TABLE decision_follow_up.weekly_acceptances
    ADD COLUMN IF NOT EXISTS replay_id text,
    ADD COLUMN IF NOT EXISTS approved_action text,
    ADD COLUMN IF NOT EXISTS success_criterion text;

CREATE TABLE IF NOT EXISTS decision_follow_up.weekly_progress (
    assignment_id uuid NOT NULL REFERENCES decision_follow_up.weekly_acceptances(assignment_id),
    stage text NOT NULL CHECK (stage IN ('reviewing','reviewed','executed')),
    reported_by text NOT NULL,
    report text NOT NULL CHECK (length(trim(report)) BETWEEN 1 AND 1200),
    business_day date NOT NULL,
    snapshot_id text NOT NULL,
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (assignment_id,stage)
);
GRANT SELECT, INSERT ON decision_follow_up.weekly_progress TO orgpilot_api;
ALTER TABLE decision_follow_up.weekly_acceptances ADD COLUMN IF NOT EXISTS scene text NOT NULL DEFAULT 'original';
CREATE TABLE IF NOT EXISTS decision_follow_up.demo_selection (
    base_replay text PRIMARY KEY, base_drop integer NOT NULL,
    selected_replay text NOT NULL, selected_drop integer NOT NULL,
    scene text NOT NULL CHECK (scene IN ('original','live','prepared'))
);
GRANT SELECT ON decision_follow_up.demo_selection TO orgpilot_api;
COMMIT;
