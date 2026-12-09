# Quickstart: Weekly Goals and Workout Streaks

## Prerequisites

- .NET 10 SDK, configured PostgreSQL/Aspire development environment, Node.js, npm, and Playwright browsers.
- Apply the additive migration to an isolated test database before API integration testing.

## Validation commands

From the repository root:

```bash
npm --prefix src/WorkoutTracker.Web run build
npm --prefix src/WorkoutTracker.Web test
dotnet build src/WorkoutTracker.UnitTests/WorkoutTracker.UnitTests.csproj
dotnet vstest src/WorkoutTracker.UnitTests/bin/Debug/net10.0/WorkoutTracker.UnitTests.dll
dotnet build src/WorkoutTracker.E2ETests/WorkoutTracker.E2ETests.csproj
dotnet vstest src/WorkoutTracker.E2ETests/bin/Debug/net10.0/WorkoutTracker.E2ETests.dll --TestCaseFilter:'FullyQualifiedName~HomeLandingPageRegressionTests|FullyQualifiedName~HomeLandingPagePerformanceTests|FullyQualifiedName~SidebarNavigationTests'
```

Run the full E2E project when supported:

```bash
dotnet vstest src/WorkoutTracker.E2ETests/bin/Debug/net10.0/WorkoutTracker.E2ETests.dll
```

The existing Web package has no lint script; do not claim one was run or add tooling solely for this plan.
On SDK 10.0.401 the original `dotnet test` commands fail because `global.json` selects Microsoft.Testing.Platform while these projects use VSTest; the commands above use their existing runner.

## Validation evidence and remaining gates

- Frontend build and 119 Vitest tests passed; the Web project build passed. Full VSTest runs passed 259 unit/API tests and 371 Chromium browser tests before the page move. After the move, 34 focused Chromium tests passed for the weekly goal, home and sidebar, including continuation, editing, retry bounds, mobile navigation, and re-entry; the full browser suite has not been rerun.
- PostgreSQL integration checks passed for revision rollback and replay, immutable goal cutoff, DST and Monday boundaries, more than 512 rows and 52 weeks, mutation invalidation, continuation concurrency/expiry/capacity, bounded cleanup, and database-wide admission. A controlled database clock exercises a goal save in New York on Sunday after the corresponding Amsterdam week has ended, then verifies Amsterdam's historical streak is unchanged. The rollover rejection test simulates the prior week in persisted continuation state. Real Web/API/PostgreSQL checks also verified goal save, reload, historical streak, and rejection of oversized declared and streamed requests.
- Security review identified request-size, retry, and admission concerns. Both request paths now bound streamed bodies, the proxy avoids automatic retries, and cancellation plus process- and database-wide admission are in place. Sustained-load and multi-replica mutation-progress testing and any deployment-wide rate limit remain unverified.
- The five-second comprehension criterion has not been evaluated with users. The 100-load measurement has not been repeated for the dedicated page. Per-request SQL statement counts and worst-case physical rows examined have not been independently instrumented. Do not treat the feature as release-ready until those gates and the security follow-up are completed.
- The longest-streak calculation scans all historical runs, not only the current run. Repeat the performance and full regression checks for this expanded workload. Apply the additive continuation migration with old API instances stopped; its revision bump invalidates outstanding calculations.
- After moving the edit button outside the summary block, the frontend build and eight focused `WeeklyGoal_` browser tests passed. The dedicated page was visually checked with the blue button below the streak block.
- Security review noted that repeated full-history calculations contend on the shared revision lock. Active continuations now renew their five-minute idle expiry, but sustained large-history load, writer progress, and deployment-wide request limits remain release gates; per-request bounds do not establish total-work or rate limits.
- Apply `MakeWeeklyGoalWritesIdempotent` with older API writers stopped: the new operation ID column is required and has no database default. Verify the deployed access boundary before release; the existing single-user dataset does not itself provide authentication.
- Idempotency covers database execution-strategy retries within one PUT, not independently retried HTTP requests. An ambiguous committed summary GET can leave a continuation consuming capacity until expiry; these remain operational limitations.

## Required scenarios

1. Empty history shows zero current progress and streak, with default goal three. Save and reload a goal, including the endpoints 1 and 2,147,483,647; reject zero, negatives, decimals, nonnumeric values, and 2,147,483,648 without changing the saved goal.
2. Count multiple completed sessions on one local day separately; ignore browser drafts. For five sessions against a goal of three, expose a progress current value of three and maximum of three, with the actual “5 of 3” available visually and to assistive technology.
3. Verify current-week goal changes affect the entire week, earlier completed weeks use the last goal event strictly before their end, and an event exactly at the boundary belongs to the new week.
4. At one instant where zone A is Monday and zone B is Sunday, read zone A's completed week; switch to B, change the goal, then return to A. The target for A's same completed week is unchanged. Check DST, year boundaries, and ambiguous/nonexistent midnight rules.
5. Seed at least two qualifying completed weeks and an earlier empty/missed week. The unfinished current week never changes the completed-week streak.
6. Edit supported exercise/effort fields through the existing API and verify the session remains counted once in its original week. Delete it through the API and verify the next summary reflects the deletion. Existing editing does not expose completion time or status changes.
7. Seed more than 512 sessions in one week and more than 52 consecutive qualifying weeks. Follow pending continuations and verify the exact result; assert each request's row, week, and indexed-lookup limits.
8. Mutate sessions or goals between batches and cross a local week boundary; the old continuation must restart, never publish stale or partial values. Exercise duplicate, concurrent, malformed, expired, wrong-zone, replayed, and capacity-limited tokens.
9. Verify loading, pending, bounded retry, errors, keyboard controls, responsive layout, and accessible progress. The workout form and draft recovery remain usable on failure.
10. Verify “Weekly goal” is the last sidebar item with a target icon, opens `/weekly-goal` on desktop and mobile, marks the active link, and supports direct entry and reload. The goal is absent from home, and re-entry refreshes the summary.
11. Verify the longest streak includes older runs across missed and empty weeks, uses each completed week's historical goal, survives batch boundaries, and excludes the unfinished current week. Confirm the edit action matches the full-width blue “Edit session” button, sits below and outside the summary block, and is hidden during loading, pending, and editing.

## Performance and release gate

Seed up to five years with 1,000 completed sessions and 260 goal changes, including multiple sessions per day and DST transitions. In the normal Web/API/PostgreSQL stack, measure 100 weekly goal page loads from the instant the page becomes available to the visible exact goal, progress, and streak. **All 100 loads must complete in under 1,000 ms**; p95 is diagnostic, not a substitute. Record the session and goal-event counts, each load's elapsed time, API query durations, p95, and any misses.

Inspect query plans and instrumentation to confirm each batch examines no more than 512 source rows, 52 completed weeks plus the current week, and 53 indexed goal lookups; verify no session details appear in summary responses. If a target is missed or measurement is unavailable, record the gap and mitigation here before release.

### Measured evidence

Before the page move, 100 home-page Chromium loads on the local real Web/API/PostgreSQL stack used 1,000 sessions over 260 completed weeks and 260 goal events. All returned the exact 260-week streak in under 1,000 ms: minimum 132 ms, p95 168.3 ms, maximum 253.6 ms, zero misses. These measurements do not establish the performance of the dedicated page. The API ran in Development mode and Web in Production mode; the database and benchmark data were isolated and have been removed. Desktop and 375 px mobile layouts were inspected.

Each load made six bounded summary requests. Their measured end-to-end response times had p95 32.8 ms and maximum 78.8 ms. [The recorded samples](performance-results.json) contain all 100 load times and 600 individual request durations; they are browser timings, not individual SQL statement timings.

`EXPLAIN (ANALYZE, BUFFERS)` on the seeded data showed a backward index-only scan for the descending keyset query (0.118 ms execution) and a backward index scan for the goal cutoff (0.017 ms execution). The first-page plan used the completion index via a bitmap scan and sort (0.155 ms execution). Code inspection confirms a 512-row `Take`, a 52-completed-week date window plus the current week, and at most one goal lookup per processed week; the integration tests cross both pagination limits. Per-request SQL statement counts and worst-case physical rows examined were not independently instrumented.

## Contract references

- [API contract](contracts/api-contract.md)
- [Data model](data-model.md)
- [UI contract](contracts/ui-contract.md)
