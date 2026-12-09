# Data Model: Workout Streaks and Weekly Goals

## Existing source entity

### WorkoutSession

Every persisted `WorkoutSession` is a completed session. Active drafts are browser-local and never count.

| Field | Source | Use |
|---|---|---|
| `WorkoutSessionId` | Existing entity | Unique completed session counted once; stable secondary pagination key |
| `CompletedAt` | Existing EF shadow property | UTC completion instant used for time-zone-specific local week grouping and indexed pagination |

The existing edit operation changes logged exercise and effort details, not completion status or time. Completion creates a session; deletion removes it. No date/status editor is introduced by this feature.

## Persisted goal history

### WeeklyWorkoutGoalChange

Append an immutable event for each accepted goal change; never overwrite a prior event. Record and order changes under the shared revision lock described below.

| Field | Type | Constraints |
|---|---|---|
| `Revision` | `long` | Unique, strictly increasing value allocated atomically with the change |
| `OperationId` | `Guid` | Unique, stable identifier for one server-side PUT execution; persisted so an execution-strategy retry within that same PUT can detect that its original event already committed |
| `ChangedAt` | UTC instant | Authoritative database time read after acquiring the revision lock; index `(ChangedAt, Revision)` for descending latest-event lookup |
| `Goal` | `int` | Whole number from 1 through 2,147,483,647; API validation and database check constraint |

Generate `OperationId` once per PUT, outside the database execution-strategy delegate, and retain it across delegate retries within that request. Under the revision lock, look up the operation before allocating a revision or appending an event. A matching committed event returns its original result; a unique index prevents the same operation from being recorded twice. A separate client request receives a new operation ID and is not deduplicated.

Before any event the goal is three. The current week uses the latest committed change at the summary snapshot. A completed week uses the most recent event strictly before its local ending instant, breaking equal-time ties by `Revision`. The chosen goal applies to the whole week.

A week's identity is the supplied IANA time-zone ID and its local Monday. Changing zones can regroup sessions and produce different week identities, but an event recorded after a particular week's end cannot change that week's goal. Switching away from a zone and back cannot overwrite or retroactively change its completed-week goals.

### WeeklySummaryRevision

A singleton revision is incremented transactionally with each committed session creation, supported session edit, session deletion, and goal event. The revision is also the ordering key for goal changes. Lock the singleton before taking the database time for a goal change and keep the lock through commit; summary snapshots coordinate with the same lock. This prevents a later-committed event from being backdated behind a completed-week summary already observed. Existing completion receipts/retries must not increment the revision twice for the same successful creation.

### WeeklySummaryContinuation

Short-lived server-side calculation state stores an opaque random token for the next step, time zone, snapshot time and local current-week identity, snapshot revision, descending `(CompletedAt, WorkoutSessionId)` cursor, current-week count, in-progress week's count, current streak, active historical run, longest run, and whether the current streak can still extend. It contains no session details. State expires after five minutes of inactivity, renewed on each pending batch; at most 20 active calculations are permitted for the dataset. On an initial GET, before checking that capacity, delete at most 20 expired or revision-invalid states, prioritizing nonexpired revision-invalid states over expired ones. On a continuation GET, cleanup is limited to expired states; validate and consume the submitted token independently so an extant revision-invalid token still receives the stale/restart response. Atomically consume and replace the token on each pending batch; an already consumed token returns an explicit restart response and never double-counts. Delete the state after a completed batch.

Before each continuation batch, check the revision and current local-week identity under the revision lock, and read the batch under the same consistent transaction. Take the revision lock before any continuation-state lock, including capacity checks and cleanup; mutations take the same revision lock before modifying source data. If revision or local week changed, invalidate the state and require a fresh calculation. An expired or invalid token cannot be used to fabricate a result. Completion returns an exact result as of the final batch's consistent snapshot; subsequent weekly goal page entry starts a fresh calculation.

## Derived summary

### CurrentWeekProgress

| Value | Definition |
|---|---|
| `WeekStartDate` | Monday of the current week in the supplied time zone |
| `CompletedSessionCount` | Count of persisted sessions in the current local week, each counted once |
| `Goal` | Latest committed goal at the calculation snapshot, or three |
| `GoalMet` | `CompletedSessionCount >= Goal` |

### CompletedWeekStreak

Starting with the week immediately before the current week, count fully elapsed weeks whose session count meets their applicable goal. Stop at the first missed or empty week. Current-week progress never extends or breaks the completed-week streak.

### LongestCompletedWeekStreak

The maximum length of any consecutive run of fully elapsed qualifying weeks across the entire available history, including runs before missed and empty weeks. A gap or missed week breaks a run; an empty history yields zero. The current week is excluded.

## Bounded calculation

- Each initial or continuation request reads at most 512 session rows, including any one-row lookahead, and processes 52 completed local weeks plus the current week; it performs at most 53 indexed latest-goal lookups. Each session is counted once; a lookahead row can be read again in the next batch.
- Read session rows before the current local week's exclusive end in descending indexed `(CompletedAt, WorkoutSessionId)` keyset pages, converting UTC instants to local dates. A gap resets the historical run; a one-row indexed lookahead jumps to the next older session without iterating empty weeks. Continue until all history is processed. A week with more than 512 rows continues across batches without prematurely determining its count.
- Resolve each local Monday and following Monday independently in the requested time zone; do not use fixed 168-hour arithmetic. At a nonexistent local midnight choose the first valid instant at or after midnight; at an ambiguous midnight choose the earlier instant. Use the same rule for all filtering, classification and goal cutoffs.
- If another batch is needed, return an explicit pending state with continuation. Do not truncate a long streak, return a partial streak as final, or download session detail. A maximum of 20 active calculations and cleanup of at most 20 expired states per request prevent abandoned work from accumulating without limit.
- A source mutation, goal change, or current-week rollover between batches requires restart rather than mixing revisions. Each successful completion is consistent with the final batch; no stale summary is retained for later page entries.
