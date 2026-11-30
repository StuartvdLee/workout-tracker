# API Contract: Post-Workout Summary and Personal Records

## Route

Extend the existing Web-proxied API:

```text
GET /api/sessions/{sessionId}
```

The route, identifier format, existing session fields, previous-session values, and error behavior remain unchanged. The completion POST and its idempotent receipt/retry contract are unchanged. No new route or client request field is introduced. Internal derived fact tables support record lookups and are maintained with source-session writes.

## Success — 200 JSON

Keep all existing response members and add a derived `summary` member. The exact JSON member casing follows the current Web JSON defaults.

```json
{
  "workoutSessionId": "00000000-0000-0000-0000-000000000001",
  "plannedWorkoutId": "00000000-0000-0000-0000-000000000002",
  "workoutName": "Strength A",
  "completedAt": "2026-11-30T09:00:00Z",
  "sets": 3,
  "exercises": [
    {
      "exerciseId": "00000000-0000-0000-0000-000000000003",
      "exerciseName": "Squat",
      "loggedWeight": "40",
      "previousWeight": "35",
      "exerciseRecord": {
        "status": "record",
        "weight": 40
      }
    }
  ],
  "summary": {
    "exerciseCount": 1,
    "completedSets": 3,
    "totalReps": 30,
    "totalWeightMoved": 1200,
    "weightStatus": "complete",
    "workoutTotalRecord": {
      "status": "record",
      "weight": 1200
    }
  }
}
```

The example omits unrelated existing response properties. Weight values are numeric kilograms in the summary; existing logged-weight values remain strings for backward compatibility.

### Summary semantics

- `exerciseCount` is the count of distinct exercise IDs in the session.
- `completedSets` is `exerciseCount × sets`, and `totalReps` is `completedSets × 10`.
- `totalWeightMoved` is the sum of usable per-set weights multiplied by the number of sets and 10 reps.
- `weightStatus` is `complete`, `partial`, or `unavailable`. It is `partial` only when a known set count and at least one usable weight exist but one or more weights are missing or malformed. It is `unavailable` when sets are unknown or no weight can be used.
- `completedSets` and `totalReps` are `null` when the legacy set count is missing. `totalWeightMoved` is `null` when unavailable; a partial result is the labeled subtotal of known values.
- `exerciseRecord.status` and `workoutTotalRecord.status` are `record`, `not-record`, or `unavailable`. Record state is based on earlier sessions only; a tie does not set a record. If no earlier comparable record exists, the relevant history is complete, and the current value is complete, status is `record`.
- Exercise comparison covers prior values for that exercise across all workouts. Workout total comparison covers only prior sessions with the same planned-workout ID.
- Record states are stored as event-time outcomes for the session. Later source-history edits/deletes adjust the heads used by future completions but do not retroactively rewrite earlier session record outcomes.
- An incomplete or malformed value is not replaced with zero. When comparison cannot be proven, status is `unavailable`.

## Failure behavior and data scope

- `404` remains the response when the requested session does not exist.
- Preserve existing non-success behavior and generic error messages for failed requests.
- Use the existing completed-workout history data scope. Do not return unrelated prior session details. The existing previous-performance behavior still reads up to 200 earlier sessions of the same workout and returns only the selected previous comparison fields.
- Read record projections by the requested session ID; do not query prior-session collections to calculate record states. On completion, compare against per-exercise/per-workout heads and update heads and projections transactionally, serializing concurrent changes to shared heads. Do not log workout weights or exercise-level history values.
- Record results are bounded to one result per distinct exercise in the requested session and one workout-total result. Projections and heads are backfilled before record states are enabled; source sessions remain authoritative. Historical detail responses use the event-time record outcome stored for that session. The separate previous-performance lookup remains capped at 200 same-workout sessions.
- No new authorization, sharing, or identity behavior is implied. Existing deployment access controls remain unchanged and are not asserted to provide SSO or user-level isolation.
