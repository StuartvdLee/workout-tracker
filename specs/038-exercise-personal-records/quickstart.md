# Quickstart: Validate Exercise Personal Records

This guide describes post-implementation validation. The feature extends the session-detail record path; see [data model](./data-model.md), [API contract](./contracts/api-contract.md), and [UI contract](./contracts/ui-contract.md) for precise semantics.

## Prerequisites

Use the repository's .NET 10 SDK, Node.js/npm, PostgreSQL, and configured Playwright browser setup documented in the root [README](../../README.md). Run API tests only against the isolated test database configured for the repository.

## Automated checks

From the repository root:

```sh
npm run build --prefix src/WorkoutTracker.Web
npm test --prefix src/WorkoutTracker.Web
dotnet build src/WorkoutTracker.UnitTests/WorkoutTracker.UnitTests.csproj
dotnet vstest src/WorkoutTracker.UnitTests/bin/Debug/net10.0/WorkoutTracker.UnitTests.dll
dotnet build src/WorkoutTracker.E2ETests/WorkoutTracker.E2ETests.csproj
dotnet vstest src/WorkoutTracker.E2ETests/bin/Debug/net10.0/WorkoutTracker.E2ETests.dll
```

Use focused test filters for `WorkoutRecordCalculatorTests`, the relevant `SessionApiTests`, and the new `WorkoutHistoryTests` cases while iterating; then run the full project suites.

## Required scenarios

1. Save a first valid weight for an exercise with no earlier malformed weight and verify it is a record; save a lower value and an equal value in later sessions and verify neither is a new record.
2. Save an improved weight for the same exercise in a different workout and verify it is still compared across workouts.
3. Create two exercises with different weight histories and verify record status does not cross exercise IDs.
4. Edit an earlier maximum and verify the edited session and later sessions receive updated statuses and weights.
5. Delete an earlier maximum and verify a later qualifying session is promoted to record; delete a later session and verify earlier session classifications do not change.
6. Include missing and malformed legacy weights: missing values are skipped, malformed nonempty values suppress affected comparisons, and correcting/deleting malformed history allows affected later classifications to be recomputed.
7. Include duplicate rows for the same exercise with different weights and verify the API marks only row(s) whose parsed decimal weight equals the session's record weight; equal maximum rows may all be marked.
8. Open a PR session, verify a trophy labeled "Personal record" beside its weight and confetti. Reload the same URL and verify confetti plays again.
9. Open a non-record session and a workout-total-only record session and verify neither gets this feature's badge or confetti.
10. Emulate reduced motion, open a PR session, and verify the badge remains while no confetti animation is added.
11. Verify the animation is decorative, removed after completion, does not capture pointer/focus, and does not cause horizontal overflow.
12. Edit or delete a session and verify the mutation enqueues affected exercises without scanning history; pending statuses remain unavailable until chronological reclassification completes.
13. Seed existing history whose legacy fact backfill is already complete but whose exercise projections are stale; verify the rollout reconciliation is idempotent and can resume after interruption.

## Performance verification

Seed an isolated test database with 1,000 completed sessions across multiple exercise IDs. Confirm the detail request reads only the requested session's record projections and introduces no additional browser request. Measure from completion of the API response through visible PR badge/confetti in the browser; at least 95% of supported-device checks must complete within 1 second after session content is available.

For session edits/deletes, verify the request only enqueues affected exercise IDs and its latency does not grow with history size. Inspect the worker query plan and confirm each transaction processes no more than 250 exercise projections in deterministic completion-time/session-ID order; pending statuses must remain unavailable between batches. Confirm unrelated exercise histories are not loaded. Record results with the implementation validation.

## Expected outcome

Automated tests confirm strict record detection, exact row-level matching, current-history updates after edits/deletes and rollout reconciliation, bounded/restartable worker batches, repeated celebrations, reduced-motion behavior, and preservation of existing completion and workout-total summary behavior.

## Implementation validation

- Frontend TypeScript build and Vitest: passed (119 tests).
- Unit/API suite: passed (225 tests, including 1,000-session mutation query-count comparison).
- E2E suite: passed (364 tests).
- Detail-page availability benchmark: 100 visits over a 1,000-session E2E mock history measured p50 19.2 ms and p95 23.2 ms; exactly 100 detail-endpoint requests were observed for 100 visits. This measures the local browser plus in-memory mock API, not a supported-device matrix or production database.
- Mutation query-count check: baseline edit issued 20 database commands; the same edit with 1,000 seeded historical sessions issued 19. The history size did not add database commands.
- Reclassification integration coverage verified a 250-row batch boundary, persisted cursor restart, generation reset, pending-status suppression, and legacy-history reconciliation.
