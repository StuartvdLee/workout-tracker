# API Contract: Exercise Personal Records

## Existing route and response

No route or response round trip is added. Continue using:

```text
GET /api/sessions/{sessionId}
```

The response retains its existing `exercises[].exerciseRecord` member:

```json
{
  "exerciseId": "00000000-0000-0000-0000-000000000003",
  "loggedWeight": "40",
  "isRecordWeight": true,
  "exerciseRecord": {
    "status": "record",
    "weight": 40
  }
}
```

Existing status values are `record`, `not-record`, and `unavailable`. `weight` is the highest valid weight recorded for the exercise in that session when available; the status indicates whether it establishes a record against earlier completed sessions for the same exercise. The additive `isRecordWeight` boolean is row-specific: it is true only for logged weights numerically equal to the record weight when status is `record`. All equal maximum rows may be true; lower, malformed, missing, or pending rows are false.

## Current-history semantics

- `record` is returned when the session's current highest valid exercise weight strictly exceeds the highest valid weight in earlier completed sessions, or it is the first valid weight when no earlier malformed nonempty weight prevents comparison.
- `not-record` is returned when a valid current weight ties or is lower than a comparable prior maximum.
- `unavailable` is returned when the current weight or required comparison cannot be established because data is malformed, or while the exercise's durable reclassification job is pending.
- Missing weights are skipped rather than treated as zero. Malformed nonempty current or earlier weights make the affected comparison unavailable until corrected or removed.
- After editing or deleting a session, statuses remain unavailable for each affected exercise until its bounded recalculation job completes; then every affected session reflects the recalculated chronological history.
- Existing histories undergo an idempotent, bounded rollout reconciliation; statuses remain unavailable until the initial scan and the relevant exercise job complete.
- The ordering is ascending session `CompletedAt` followed by `WorkoutSessionId`; ties in weight do not establish a new record.
- Workout-total record response semantics remain unchanged from feature 037.

The API route, authorization/access scope, 404 behavior, completion receipt flow, and existing response members remain unchanged. Record reads stay filtered by requested session ID.

## History mutation behavior

The existing session update and delete operations maintain source records, exercise contributions, per-exercise heads, and durable reclassification queue entries within their existing database transaction. Workers update at most 250 exercise-session projections per transaction. A failed operation must not leave the source history and queue state inconsistent.

No new endpoint or browser request is required; the response is extended with the row-specific `isRecordWeight` value. Exercise names and recorded weights continue to use existing validation, parsing, and response conventions.
