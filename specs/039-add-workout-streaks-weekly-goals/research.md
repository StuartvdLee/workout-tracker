# Phase 0 Research: Workout Streaks and Weekly Goals

## Weekly goal page and completed sessions

**Decision**: Show the existing goal display on its own `/weekly-goal` page, linked as the last sidebar item with a target icon; proxy through the existing Web/API path and count persisted `WorkoutSession` records by their UTC `CompletedAt` shadow property. Active drafts are browser-local and do not count. The original home-card placement was superseded by the user's subsequent direction.

**Rationale**: Prior plans 036–038 reuse the single-user history dataset. Existing session edits change exercise/effort fields, not completion status or time; deletion removes the session. No new session editor or identity model is needed.

**Alternatives considered**: Downloading full `/api/sessions` history (unbounded details); introducing account isolation or completion-date editing (outside feature scope).

## Calendar boundaries and immutable goal events

**Decision**: Interpret local Monday weeks in the browser's current IANA zone. Append goal changes as immutable UTC-timestamped events ordered by transactional revision. Current weeks use the latest committed goal; completed weeks use the last event strictly before their zone-specific ending instant.

**Rationale**: A row upserted by Monday date can overwrite a week already elapsed in a different time zone. Immutable events prevent a later goal update from backdating into an already observed completed week. Switching zones can regroup sessions, but switching back preserves the earlier zone-specific week's goal. The current goal applies to the whole current week.

**Alternatives considered**: One mutable target for all history (retroactive changes); upserting by local date (time-zone boundary overwrite); fixed UTC weeks or fixed 168-hour intervals (wrong local/DST boundaries).

## Bounded, consistent history processing

**Decision**: Page completed sessions with indexed descending keysets. Each request reads at most 512 session rows including lookahead, processes 52 completed weeks plus current week, and performs at most 53 indexed goal lookups. Continue past missed weeks to find the longest historical run, jumping empty gaps using indexed lookahead. Store short-lived opaque continuation state, and fence each batch with a transactional singleton revision covering session creation, supported edits, deletion, and goal changes. Return pending until both exact streaks are known.

**Rationale**: Reading all session timestamps per request is unbounded, contrary to the constitution. Fixed-size batches retain exact histories of arbitrary length without a silently truncated streak. A revision fence rejects mixed-history results when mutations occur during paging. The five-year representative workload remains subject to an all-100-loads-under-one-second release check.

**Alternatives considered**: Read all history synchronously (unbounded); cap streak history to five years (incorrect); return a partial streak as final (misleading); cache weekly totals without transactional invalidation (stale after edits/deletes).

## Access and validation

**Decision**: Preserve the existing single-user dataset and unverified deployment access scope. Validate IANA zones and integer targets from 1 through 2,147,483,647. Limit continuation state to 20 active calculations, expire it after five minutes, and bound cleanup. Use generic errors and safe text rendering.

**Rationale**: This matches the explicit, bounded specification while avoiding new sharing or a speculative authentication rollout. Stateful tokens cannot supply arbitrary partial counts and must be checked against revision, zone, week, and step.

## Prior plans

- **036 — Workout Statistics Dashboard**: Existing single-user history scope and local-calendar conventions.
- **037 — Post-Workout Summary and Personal Records**: Preserve source sessions and completion/retry behavior.
- **038 — Exercise Personal Records**: Use bounded work and transactional safeguards where historical recalculation is needed.
- **033 — Sticky Exercise Column**: Verify actual layout and accessibility in a browser.
