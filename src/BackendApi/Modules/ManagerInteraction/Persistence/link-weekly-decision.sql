-- One-time link for the confirmed pre-upgrade assignment. The snapshot alone matches two replays.
UPDATE decision_follow_up.weekly_acceptances w
SET replay_id=r.replay_id,
    approved_action=split_part(q.payload::jsonb->>'answer_fa',chr(10),3),
    success_criterion=split_part(q.payload::jsonb->>'answer_fa',chr(10),4)
FROM agent_jobs.question_answers q, run_control.runs r
JOIN run_control.jobs j ON j.run_id=r.id AND j.stage='snapshot' AND j.state='succeeded'
WHERE w.job_id=q.job_id AND w.replay_id IS NULL AND w.confirmed_at IS NOT NULL AND w.assignment_id IS NOT NULL
AND w.job_id='agent-90a9f6f8599c36189b6c4f5fca4869ab943da2dbca75c0898e1fa36408f9f345'
AND j.result=w.snapshot_id AND r.drop_day=61
AND r.replay_id='7d81a8ea96f880f550f600ce52d4a16753ff7dbffd5064751dde36e7b38dd852';
