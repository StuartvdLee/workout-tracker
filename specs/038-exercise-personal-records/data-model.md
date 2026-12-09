# Data Model: Exercise Personal Records

This feature reuses the saved workout history and derived record projections introduced in feature 037. Workout sessions and logged exercise weights remain authoritative; exercise record classifications are recomputed from the current chronological history after edits and deletes. Reclassification is durable and asynchronous, with a pending state preventing partially refreshed records from being presented as current.

## Source data

| Entity | Relevant fields | Use |
|---|---|---|
| `WorkoutSession` | `WorkoutSessionId`, `PlannedWorkoutId`, shadow `CompletedAt`, `Sets` | Establishes the chronological order and parent session for each exercise result. `WorkoutSessionId` is the deterministic tie-breaker for equal completion times. |
| `LoggedExercise` | `LoggedExerciseId`, `WorkoutSessionId`, `ExerciseId`, nullable `LoggedWeight` | Supplies the recorded weight contribution for an exercise in a session. |

`LoggedExercise.LoggedWeight` is nullable optional text and is parsed using the existing supported-weight rules. Missing values are not treated as zero and are skipped in comparisons. Malformed nonempty values make the containing session and subsequent comparisons unavailable until corrected or removed.

## Exercise record projection

`ExerciseRecordProjection` remains one row per session and exercise, with its existing values:

| Field | Meaning after this feature |
|---|---|
| `WorkoutSessionId`, `ExerciseId` | Stable identity of the exercise occurrence being classified. |
| `CurrentMaximumWeight` | Nullable; highest valid recorded weight for this exercise in this session, if available. |
| `HasMalformedWeight` | Whether the session contains a nonempty weight that cannot be parsed. |
| `RecordWeight` | Nullable; highest valid weight recorded for this exercise in the session, when available; refreshed from current history on edit/delete. |
| `PriorMaximumWeight` | Maximum valid weight in earlier current-history sessions for the same exercise. |
| `PriorMalformedCount` | Count of earlier sessions that contain a malformed weight for this exercise. |
| `RecordStatus` | Enum `record`, `not-record`, or `unavailable`, calculated in chronological order from current session history. While reclassification is pending, the API reports `unavailable` regardless of any partially written projection status. |

Add a durable per-exercise reclassification job with a generation, chronological cursor, and accumulated prior-comparison state, plus a singleton reconciliation state for the one-time existing-history scan. These are derived-work state only; source sessions remain authoritative. New queue/status indexes and a schema migration are required.

## Classification rules

For each exercise, process its session projections by ascending `CompletedAt`, then `WorkoutSessionId`:

1. A session with a valid current maximum, no malformed current weight, and no earlier malformed history is `record` when there is no prior maximum or its weight is strictly greater than that maximum.
2. A valid current maximum at or below the prior maximum is `not-record`; equality is a tie, not a new record.
3. A missing current maximum or malformed current/prior comparison is `unavailable`.
4. After classifying a session, incorporate its valid maximum and malformed-value state into the prior state used for later sessions.
5. Workers process at most 250 projections per transaction, persisting the cursor and accumulated comparison state after each batch. The API reports `unavailable` for an exercise while its job is pending, so partially refreshed projection rows cannot produce badges or confetti.
6. A historical edit or deletion updates source contributions and enqueues each affected exercise in the same transaction. Enqueueing increments the job generation and resets its cursor, so concurrent changes cannot finalize a stale calculation. No full-history scan occurs in the request transaction.
7. An idempotent rollout scan enqueues existing exercise histories in batches. The singleton reconciliation state keeps exercise statuses unavailable until the scan has enqueued all exercises; per-exercise pending jobs keep each timeline unavailable until its own recalculation finishes.

This ordering makes the first valid result a first record and allows a later session to become a record when an earlier maximum is changed or deleted. If a malformed earlier weight is later corrected or deleted, later comparisons are recalculated from the corrected history.

## Other record data

`WorkoutTotalRecordProjection` and `WorkoutTotalRecordHead` continue to serve the workout-total summary described in feature 037. This feature does not reclassify workout-total records, change their event-time semantics, or trigger confetti for a workout-total record alone.

## Lifecycle and consistency

- New completion continues to create exercise projections and update the exercise head within the existing transaction.
- Session edit/delete updates source rows, contributions, affected exercise jobs, and heads atomically; bounded worker transactions update classification projections.
- Detail reads continue to fetch projections by `WorkoutSessionId`; no historical scan is added to the read path.
- Projection recalculation is restricted to the affected `ExerciseId` and uses deterministic chronology with a hard batch limit of 250 projections per transaction.
- Detail reads use the existing session-keyed projections plus bounded pending-state lookups; no history scan is added to the read path.
- The rollout scan and queue processing are idempotent and recoverable after interruption; rebuilding from source sessions must produce the same record statuses as the live mutation path.

## Row-level badge projection

The session-detail response provides a per-logged-exercise `isRecordWeight` boolean. It is true only when the exercise's status is `record` and that row's parsed decimal `LoggedExercise.LoggedWeight` equals the exercise projection's `RecordWeight`. Equal maximum entries may each be true; lower entries, malformed/missing values, and pending histories are false.
