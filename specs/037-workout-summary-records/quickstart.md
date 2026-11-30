# Quickstart: Validate Post-Workout Summary and Personal Records

This guide describes post-implementation validation. Resolve any open performance gate below before release. See [data model](./data-model.md), [API contract](./contracts/api-contract.md), and [UI contract](./contracts/ui-contract.md) for precise behavior.

## Prerequisites

Use the repository's .NET 10 SDK, Node.js/npm, Docker, PostgreSQL, and Playwright browser setup documented in the root [README](../../README.md). Configure an isolated PostgreSQL test database through `TEST_DB_CONNECTION`; do not use production or another user's workout data.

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

The test projects use the VSTest adapter under the repository's current test-platform configuration; use `dotnet vstest` to execute built assemblies.

### Results recorded for this implementation

- `npm run build --prefix src/WorkoutTracker.Web`: passed.
- `npm test --prefix src/WorkoutTracker.Web`: passed, 119 tests.
- Unit/API project build: passed with no warnings or errors; `dotnet vstest` passed all 206 tests.
- E2E project build: passed with no warnings or errors; `dotnet vstest` passed all 356 tests.
- `dotnet ef migrations has-pending-model-changes` reported no pending model changes. The installed EF tool (9.0.8) is older than the EF runtime (10.0.15).
- `git diff --check`: passed after the final changes.
- After the responsive and gold-record UI refinements, `npm run build --prefix src/WorkoutTracker.Web` passed and Vitest passed all 119 tests. The E2E project rebuilt cleanly; the responsive summary and record-highlight focused browser tests passed (2 tests). The full suites were not rerun after these last UI changes.

The 1,000-session/100-trial latency measurement and 1k/10k/100k `EXPLAIN (ANALYZE, BUFFERS)` gate have not been run, so the performance target is not claimed. The personal-record calculations use the new indexed session projections and heads, and the feature adds no browser request. The session-detail response also retains the existing bounded (200-session) previous-performance lookup to preserve established comparison behavior. It selects only previous comparison values and is separate from all-history record calculation; query-plan measurement for this lookup is still outstanding. The earlier plan's stronger “no historical rows on detail” criterion is not met by this preserved behavior.

**Startup caveat:** the default Aspire/Npgsql retry execution strategy rejects the backfiller's explicit transaction during normal API startup. The preview was started with retries disabled through `Aspire__Npgsql__EntityFrameworkCore__PostgreSQL__DisableRetry=true`; a normal-startup verification and source-level fix remain outstanding.

Focused calculation/API cases must cover:

- Three and five sets across multiple saved exercises, checking exercise count, completed sets, reps, and exact decimal weight totals.
- Partial weights, all-missing weights, malformed legacy weights, and sessions with a null legacy set count.
- Exercise records where the highest prior weight belongs to a different planned workout; ties and values from unrelated exercises must not create records.
- Same-workout total records, non-comparable totals from other workouts, and incomplete prior totals.
- A qualifying prior exercise result beyond the current 200-session previous-performance scan limit.
- Record-projection/head creation and idempotent chronological backfill, plus freshness after session edits/deletes and event-time behavior after planned-workout deletion. Verify historical record outcomes remain event-time snapshots.
- Concurrent completions sharing an exercise or planned-workout head must serialize so each record outcome reflects the committed preceding head.
- Existing completion POST idempotency, retry, history, and session-detail regressions.

## End-to-end scenarios

1. Complete a workout with a known set count and weights. Save it and verify the existing session-detail route immediately displays the workout name/date, summary totals, and exercise details.
2. Use a fixture with a stronger prior weight for the same exercise in a different workout. Verify no exercise-record callout appears beside the row; only a same-workout total record is shown in the summary.
3. Give another workout a larger total than the saved workout. Verify its total is not compared; then add a prior larger total for the same workout and verify the current session is not marked as a record.
4. Open sessions with partial weights, no weights, malformed legacy values, and a missing set count. Verify partial/unavailable labels and no fabricated zeroes or unsupported records.
5. At 320, 440, 600, 768, 956, 1,024, and 1,440 CSS-pixel viewports, verify summary text stays inside its metric cards and words do not split across lines. The grid uses one column at summary-card widths of 15rem or narrower, two columns by default, and four at 40rem or wider. Use keyboard and screen-reader inspection to verify the completion message and record labels without color dependence. Verify the gold record metric and readable text in both light and dark themes.
6. Retry a completion after an uncertain response. Verify idempotent completion still resolves to the same saved session and summary.

## Performance verification

Seed an isolated representative PostgreSQL test database with 1,000 completed sessions, including multiple workouts, repeated exercises, complete totals, and legacy/malformed values. Use the normal Web/API path and a supported browser. Measure 100 completion-to-summary trials from activation of Save through the correct summary becoming visible; include failed or incorrect results as failures. At least 95 trials must complete correctly within 2 seconds. Record the browser, runtime, database, fixture shape, and measured latency distribution.

Audit browser requests to confirm the feature adds no request beyond the existing completion save and session-detail/chart flow. Confirm API record reads use normalized facts filtered by current exercise IDs or current planned-workout ID and return no unrelated prior-session records. Measure the separate existing previous-performance query, which is capped at 200 same-workout sessions; do not treat it as the record lookup.

Seed projections and heads at 1,000, 10,000, and 100,000 historical sessions. Capture `EXPLAIN (ANALYZE, BUFFERS)` for the session-keyed record projection read, the existing bounded previous-performance query, a new-completion head lookup/update, and top-value head repair after deleting the current maximum. Verify record reads do not scan prior-session rows, the previous-performance query stays within its 200-session cap, head operations use primary-key or indexed top-value lookups rather than sequential history scans, and record-response size stays bounded by one row per distinct current exercise plus one workout-total row. Record plans, rows, buffers, database version, and latency; any all-history record scan or head-repair full scan fails the performance gate and must be fixed before release.

## Expected outcome

All automated suites pass; API summaries match persisted session data and history rules; the UI differentiates complete, partial, unavailable, and record states accessibly; the performance target is demonstrated rather than assumed.
