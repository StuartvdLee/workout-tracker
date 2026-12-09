# API Contract: Weekly Workout Goal

The existing Web proxy forwards both routes. The resource uses the existing single-user dataset; requests do not accept a user identifier.

## Read current progress

`GET /api/workout-goals/weekly?timeZone={iana-time-zone}[&continuation={opaque-token}]`

`timeZone` is a required recognized IANA time-zone identifier. Initial requests omit `continuation`. Each request processes at most 512 completed-session rows and 52 elapsed weeks plus the current week, with at most 53 indexed goal lookups; see [data model](../data-model.md). Responses contain no session or exercise details.

### Complete — 200 JSON

```json
{
  "status": "complete",
  "currentWeek": {
    "weekStart": "2026-12-07",
    "completedSessions": 2,
    "goal": 3,
    "goalMet": false
  },
  "completedWeekStreak": 4,
  "longestCompletedWeekStreak": 8
}
```

The current week is Monday midnight through the next Monday midnight in the supplied zone. The current goal is the latest committed goal at the snapshot or `3`. Each completed week's goal is the last event strictly before that week's ending instant; ties use revision order. `completedWeekStreak` counts elapsed qualifying weeks before the current week and stops at the first missed or empty week. `longestCompletedWeekStreak` is the maximum consecutive run of qualifying completed weeks across all history, including runs before missed or empty weeks. Both exclude the unfinished current week.

### More work — 202 JSON

```json
{
  "status": "pending",
  "continuation": "opaque-server-issued-token"
}
```

Repeat the GET with the same zone and the returned token to process the next bounded batch. `pending` contains no partial count or streak and MUST NOT be presented as a completed result. The token references expiring server-side state rather than a client-supplied count. Each step consumes its token; a retry of a consumed token receives `410` and must restart, never double-count.

### Failure and restart

- `400 Bad Request` for missing/unrecognized time zone or malformed token.
- `409 Conflict` if a submitted continuation is still present but its revision, time zone, or local current week changed. Discard partial state and restart from an initial GET.
- `410 Gone` if the token expired, was consumed, or was removed by bounded stale-state cleanup. Restart from an initial GET.
- `429 Too Many Requests` when the 20 active-continuation limit or the process-local or database-wide 20-request admission limit is reached; show retry feedback, not zero progress.
- `5xx` for persistence/service failure. Client retries/restarts must be bounded and failure must remain visible.

Tokens expire after five minutes of inactivity; each pending batch receives a fresh five-minute expiry. On an initial GET, before checking the 20-state capacity, delete at most 20 expired or revision-invalid states, prioritizing nonexpired revision-invalid states over expired rows. A continuation GET cleans expired rows only, then validates and consumes its submitted token; a stale token still present receives `409`, while one already removed by initial-GET cleanup receives `410`. Validate token ownership against the single dataset, zone, revision, week identity, and expected step; serialize concurrent use of the same state using the lock order in the data model.

## Update current goal

`PUT /api/workout-goals/weekly`

```json
{
  "goal": 4,
  "timeZone": "Europe/Amsterdam"
}
```

`goal` must be a whole number from 1 through 2,147,483,647 inclusive. Validate both fields. The server creates one stable operation ID per PUT invocation and persists it on the immutable goal event. Under the singleton revision lock, check for that operation ID before allocating a revision; if it already committed, return the original result without appending again. Otherwise obtain authoritative database time, append the event, and increment the revision in the same transaction. This makes server execution-strategy retries within that same PUT safe after an ambiguous commit acknowledgement and prevents a replay from overwriting an intervening save or moving the change to a later week. A separate client retry is a new PUT with a new operation ID and is not deduplicated. The new goal applies to the entire current local week; older completed weeks use the event in force before their own ending instant. Concurrent changes serialize in revision order.

### Success — 200 JSON

```json
{
  "weekStart": "2026-12-07",
  "goal": 4
}
```

### Failure

- `400 Bad Request` for malformed JSON, an invalid/out-of-range goal, or missing/unrecognized time zone. Leave the prior goal unchanged.
- `413 Payload Too Large` for a request body over 4,096 bytes, including streamed bodies. Both the Web proxy and API enforce this limit.
- `5xx` for persistence failure; do not report the goal as saved.

## Freshness and privacy

Session creation, supported edits, deletion, and goal changes increment the singleton revision in the same transaction as the mutation. Continuations invalidate on revision or week changes, so no result combines batches from different histories. A subsequent weekly goal page entry starts a fresh calculation. Use indexed keyset scans, parameterized EF queries, bounded batches, generic errors, and no workout-detail logging. Existing deployment access controls remain unchanged; these routes do not add accounts or claim per-user isolation.
