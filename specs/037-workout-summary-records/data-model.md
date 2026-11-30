# Data Model: Post-Workout Summary and Personal Records

Summary values are derived from existing completed workout sessions when the session-detail response is read. Record projections and per-key heads are persisted derived data used to keep all-history comparisons out of the detail-read path; source sessions remain authoritative.

## Existing source data

| Source | Relevant values | Rules |
|---|---|---|
| `WorkoutSession` | `WorkoutSessionId`, nullable `PlannedWorkoutId`, `WorkoutName`, nullable `Sets`, nullable `OverallEffort`, shadow `CompletedAt` | The set count is session-wide and applies to each saved exercise. Legacy sessions may have no `Sets` value. |
| `LoggedExercise` | `LoggedExerciseId`, `ExerciseId`, nullable `LoggedWeight` text, nullable `Effort` and `Sequence` | A logged exercise is one performed exercise in the saved session. A usable `LoggedWeight` is the per-set weight for that exercise. |
| `PlannedWorkout` | `PlannedWorkoutId` and `Name` | Defines the identity boundary for workout-total records; different planned workouts are never compared. |

These are existing records in `workout_sessions` and `logged_exercises`. The new record facts require a schema migration and a bounded, idempotent backfill before record states are enabled.

## Derived workout summary

| Value | Derivation | Missing-data behavior |
|---|---|---|
| Workout name/date | Saved name (existing fallback to planned workout name) and session completion instant | Render available source values; do not fabricate missing metadata. |
| Exercise count | Count of distinct exercise IDs represented by saved exercise entries | A missing weight does not remove a performed exercise from the count. |
| Completed sets | `session Sets × distinct saved exercise count` | Unavailable when the historical session has no set count; zero when the known exercise count is zero. |
| Total reps | `completed sets × 10` | Unavailable when completed sets are unavailable. |
| Total weight moved | Sum each usable per-set weight × session Sets × 10 across distinct saved exercises | Complete when every weight is numeric; partial when at least one weight is usable but one or more are missing or malformed; unavailable when no weight is usable or the session set count is missing. Never substitute zero for a missing/malformed weight. |

Use decimal arithmetic for numeric weights. A blank/null weight is absent; a nonblank value that cannot be parsed is malformed. Show the known subtotal as partial only when at least one usable value and a known set count exist. Preserve the existing weight unit (kg). A malformed nonblank value also makes the corresponding record comparison unavailable because its magnitude cannot be established.

## Derived personal-record states

Each comparison has one of three states: `record`, `not-record`, or `unavailable`. A record requires a strictly greater value than every comparable prior value. If no comparable prior session exists and the current value is complete, the current result is a first record.

### Exercise personal record

- Compare the highest usable per-set weight for the current exercise with earlier numeric weights for the same exercise ID across all planned workouts.
- Do not compare different exercise IDs.
- A missing current weight or a nonblank malformed historical value for the same exercise makes the comparison unavailable.
- A numeric tie is not a new record.

### Workout total-weight record

- Compare the current complete total only with earlier sessions having the same non-null planned-workout ID.
- A prior session total is comparable only when its set count and all exercise weights needed for its total are available and valid.
- If current or prior same-workout data is incomplete, the comparison is unavailable; an incomplete subtotal never creates a record.
- A different planned-workout ID is never included in the comparison.

## Bounded record projections and heads

The derived tables are indexes, not authoritative workout data:

| Projection/head | Grain and values | Indexes |
|---|---|---|
| Exercise record projection | One row per session and distinct exercise; current highest numeric per-set weight for head maintenance, immutable record weight/status snapshot, current malformed-value flag, prior numeric maximum, and prior malformed-history flag | Unique session/exercise key; exercise ID and current numeric contribution for indexed replacement-head lookup |
| Workout total projection | One row per session; current total/completeness for head maintenance, immutable record total/status snapshot, prior complete maximum, and prior-incomplete-history flag | Unique session key; planned-workout ID and current complete-total contribution for indexed replacement-head lookup |
| Exercise record head | One row per exercise; current highest numeric per-set weight and count of malformed historical facts | Primary key on exercise ID |
| Workout total head | One row per planned workout; current highest complete total and count of incomplete historical totals | Primary key on planned-workout ID |

On completion, compare the current session against only the relevant head rows, store the outcome in its per-session projections, and update the heads. The record portion of a session-detail response fetches projections by session ID only and returns at most one exercise record result per distinct exercise plus one workout-total result. Separately, the existing previous-performance behavior reads at most 200 earlier sessions of the same workout to select prior exercise/session comparison values; this bounded lookup is not used to calculate record states. If editing or deleting a contribution removes a head maximum, replace it with a single indexed top-value lookup over the contribution projections.

Serialize concurrent updates to a shared exercise or workout head within the source-write transaction, locking keys in deterministic order so each record outcome reflects the committed preceding state.

## Fact lifecycle

- Create, edit, and delete projections/contributions and update heads in the same database transaction as the corresponding source-session change. A session edit refreshes its current contribution without rewriting its immutable event-time record weight/status snapshot; deleting a session removes its projections and updates affected heads.
- When a planned workout is deleted, source sessions lose that planned-workout identity under the existing relationship. Retain their event-time workout-total projections and head as historical snapshots; no new session can refer to the deleted identity, and exercise projections remain valid across workouts.
- Backfill projections chronologically in bounded, idempotent batches, maintaining heads as batches advance. Do not enable record statuses until the backfill is complete; source rows remain authoritative for rebuilding projections and heads.
- Record outcomes are snapshots of the history known when each session was completed. Later edits/deletes update heads for future completions but do not rewrite older event-time outcomes; editing a session refreshes that session's outcome against its stored prior-head values.
- Reconciliation tests compare projections and heads with source rows after create, edit, delete, and backfill replay. Any transaction failure leaves source and derived data unchanged together.

## Lifecycle and freshness

Summary values are calculated from current source records on each session-detail read. Record projections are fetched by session key and retain event-time outcomes; heads are refreshed transactionally when source sessions change and govern future completions. The existing bounded previous-performance query remains independent of these record facts. The existing completion receipt and retry lifecycle remains authoritative; a retried completion continues to resolve to its original saved session.
