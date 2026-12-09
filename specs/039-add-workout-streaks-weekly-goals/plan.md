# Implementation Plan: Workout Streaks and Weekly Goals

**Branch**: `039-workout-streaks-weekly-goals` | **Date**: 2026-12-09 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `specs/039-add-workout-streaks-weekly-goals/spec.md` (issue #195)

## Summary

Add a dedicated weekly goal page with current-week progress, current completed-week streak, and longest completed-week streak. Link it as the last sidebar item with a target icon. Reuse the existing single-user dataset and count persisted completed sessions. Store immutable, time-ordered goal changes so changing time zones cannot overwrite a previously completed week's goal. Compute exact streaks without loading unbounded history: process indexed source records in bounded request batches with an opaque continuation and a transactional revision fence. Show pending rather than an incomplete or stale result.

Existing session edits change exercise/effort details but not completion time or status; this feature preserves that behavior and adds no date/status editor. Session creation and deletion, as well as supported edits, are reflected by invalidating in-flight summaries and recalculating from current source records.

## Technical Context

**Language/Version**: C#/.NET 10; vanilla TypeScript ~7.0.2; CSS.

**Primary Dependencies**: Existing ASP.NET Core minimal APIs, EF Core/Npgsql, .NET Aspire, xUnit, Vitest, and Playwright; no new runtime dependency.

**Storage**: PostgreSQL `WorkoutSession` rows and indexed `CompletedAt` shadow property remain authoritative. Add immutable goal events, a singleton mutation revision, and expiring continuation state through additive migrations. No persisted per-week session aggregate, account, or user-identity model.

**Testing**: Unit and PostgreSQL API integration tests; frontend build and Vitest; focused Playwright weekly-goal and sidebar tests and real-stack performance measurements.

**Target Platform**: Existing responsive web application and .NET API/Web deployment.

**Project Type**: Web application.

**Performance Goals**: In all 100 representative loads, the goal, current progress, and exact streak become visible within 1,000 ms of the weekly goal page becoming available, with up to five years, 1,000 completed sessions, and 260 goal changes. Report p95 for diagnostics only.

**Constraints**: Monday local weeks in the browser's current IANA zone; DST-safe independent boundaries; default goal three; integers 1–2,147,483,647; current week excluded from completed-week streak; goal for a completed zone-specific week chosen strictly before its ending instant; exact untruncated result; bounded per-request work and explicit pending/restart states.

**Scale/Scope**: One sidebar-linked weekly goal page and weekly-goal GET/PUT resource, three small persistence models and two additive migrations, plus transactional revision bumps on existing source mutation paths. No new identity, sharing, or external service.

## Constitution Check — Pre-Research

| Principle | Gate and evidence planned | Status |
|---|---|---|
| I. Code quality | Follow existing API, Web proxy, EF, page, sidebar, and fixture patterns; use goal events and source sessions as authoritative records. | PASS, subject to review |
| II. Tests prove behavior | Require unit, PostgreSQL integration, and browser tests for week boundaries, goals, bounded continuation, mutations, revision races, and accessibility. | PASS, subject to tests |
| III. Security by default | Validate goals, zone IDs, opaque continuation tokens and request sizes; bound active jobs, retries, and cleanup. Preserve the existing single-user scope without claiming user-account isolation. | PASS for this scope; deployment controls remain unverified |
| IV. Consistent UX | Keep the home workout form independent of goal loading and errors; distinguish pending, current-week progress, both streaks, and save failure; use valid accessible progress values. | PASS, subject to verification |
| V. Performance | Bound each request to 512 session rows, 52 completed weeks plus the current week, and 53 indexed goal lookups; measure all 100 representative loads against the one-second target. | PASS in design, subject to measurement |

## Project Structure

```text
specs/039-add-workout-streaks-weekly-goals/
├── spec.md, plan.md, research.md, data-model.md, quickstart.md
├── contracts/api-contract.md, contracts/ui-contract.md
└── tasks.md, checklists/requirements.md

src/WorkoutTracker.Infrastructure/Data/Models/
  # Goal event, singleton revision, and expiring continuation entities.
src/WorkoutTracker.Infrastructure/Data/WorkoutTrackerDbContext.cs
src/WorkoutTracker.Infrastructure/Data/Migrations/
  # Model mapping, constraints, indexes, and additive migration.
src/WorkoutTracker.Api/Program.cs
  # Route registration and revision-fenced existing session writes.
src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs
  # Weekly resource and bounded batch processing.
src/WorkoutTracker.Api/WeeklyWorkoutGoalCalculator.cs
  # Local week and time-zone boundary rules.
src/WorkoutTracker.Web/Program.cs
  # Status-preserving proxy for weekly GET/PUT.
src/WorkoutTracker.Web/wwwroot/ts/pages/weekly-goal.ts
src/WorkoutTracker.Web/wwwroot/ts/main.ts
src/WorkoutTracker.Web/wwwroot/index.html
src/WorkoutTracker.Web/wwwroot/css/styles.css
  # Accessible page, sidebar link, and continuation handling.
src/WorkoutTracker.UnitTests/Api/
src/WorkoutTracker.E2ETests/E2E/HomeLandingPageRegressionTests.cs
src/WorkoutTracker.E2ETests/E2E/SidebarNavigationTests.cs
src/WorkoutTracker.E2ETests/Infrastructure/WebAppFixture.cs
  # Focused calculator, API, fixture, and browser coverage.
```

**Structure Decision**: Extend existing projects with `/weekly-goal` and its sidebar link. Persist immutable events for goal history, not weekly session totals. The continuation state is temporary derived work, invalidated whenever source history changes. Session edits do not change the completion week or count; session creation and deletion do.

## Phase 0: Research

See [research.md](./research.md). The design follows prior plans 036–038 and resolves the analysis findings by preserving historical goal events across zone changes, bounding each database batch, and matching actual session editing capabilities.

## Phase 1: Design Outputs

- [Data model](./data-model.md): Source entities, immutable goal events, revision fence, continuation state, and bounded calculation.
- [API contract](./contracts/api-contract.md): Goal input bounds and complete/pending/restart/error responses.
- [UI contract](./contracts/ui-contract.md): Accessible progress semantics and pending/error/retry behavior.
- [Quickstart](./quickstart.md): Targeted checks and reproducible usability and performance criteria.

## Implementation Sequence

1. Add goal-event, singleton revision, and expiring continuation models, indexes, constraints, migration, and isolated test fixtures.
2. Allocate goal-event revisions under the singleton lock and transactionally bump revision for successful session creation, supported edit, and deletion. Preserve completion receipt idempotency and existing source operations.
3. Implement zone-aware current-week and completed-week calculations with ordered goal-event lookups. Each request reads at most 512 session rows including lookahead and processes 52 completed weeks plus the current week, and performs at most 53 indexed goal lookups. Resume exactly from server-side state, continuing past missed weeks to find the longest streak.
4. On every batch, verify the recorded revision, zone, and local current-week identity within a consistent transaction; reject/restart stale or expired continuations. Limit active states and cleanup work. Test duplicate continuation requests and concurrent writes.
5. Add GET/PUT endpoints and Web proxies. The final contract supports `202 pending` with continuation and `200 complete`; never invent a partial completed-week streak.
6. Render the current goal and exact current and longest streaks on the dedicated page, linked last in the sidebar with a target icon. Place the full-width blue edit action below and outside the summary block. Continue bounded batches with a loading state, bounded restart attempts, accessible feedback, and a semantic progress value clamped to its goal while retaining the actual count in text.
7. Run the tests and measurements in [quickstart.md](./quickstart.md); record failures, mitigations, or unavailable evidence rather than claiming success.

## Test Strategy

### Unit and API tests

- Check local Monday, year rollover, DST, ambiguous/nonexistent midnight, and two distinct sessions on one day.
- Check minimum and maximum goals, invalid input, no changes, same-week changes, and chronological goal-event tie order.
- Switch from a zone already in a new week to a zone still in the prior week, change the goal, then return: previously completed weeks in the first zone retain their original target.
- Verify empty/missed weeks, over-goal sessions, current-week exclusion, goal inheritance, and histories longer than a single batch.
- Verify the longest streak across older runs, large gaps, batch boundaries, and the earliest representable week, including recalculation after deletion.
- Seed more than 512 sessions in one week and more than 52 qualifying weeks; verify exact untruncated results and per-request caps.
- Verify duplicate, expired, malformed, cross-zone, concurrent, and replayed continuations; revision/week rollover restarts must not double-count or present partial results.
- During a multi-batch calculation, create, edit, or delete a session and save a goal; confirm revision changes are transactional, stale jobs restart, and retried completion receipts do not double-increment.
- Exercise the supported real session edit/delete endpoints. An edit preserves the count and week; deletion changes the next exact summary.

### Browser tests

- Verify current progress, goal edit/save/reload, both distinct streak labels, the edit button's placement and visibility, over-goal accessible text and valid progress range, and empty history.
- Verify pending continuation, bounded restart, expired token, invalid input, load/save errors, keyboard access, narrow layout, and that workout selection/draft recovery remain available.
- Verify sidebar order, icon and active state, mobile navigation, direct entry and reload, page re-entry, and absence of goal controls and requests on home.

### Regression and security gates

Run frontend build/Vitest in `src/WorkoutTracker.Web`, focused API/unit tests, and focused Playwright goal and sidebar tests. There is no existing frontend lint script; record that fact rather than claiming it ran. Request the repository's SE: Security review for new input, persistence, continuation, and mutation paths. Keep existing completion/retry and history tests passing.

## Performance Budget and Measurement

| Budget | Target | Verification |
|---|---|---|
| Visible result | Every one of 100 loads is under 1,000 ms from weekly goal page available to exact goal, progress, and streak, with up to five years, 1,000 sessions, and 260 goal changes | Real Web/API/PostgreSQL Playwright timing; p95 is reported only as additional information |
| Per-request source processing | At most 512 session rows, 52 completed weeks plus current week, and 53 indexed goal lookups | Instrumented integration tests with more than 512 sessions in one week and more than 52 qualifying weeks |
| Temporary state | At most 20 active calculations for the dataset, five-minute expiry, bounded cleanup, one-use continuation tokens | API tests for concurrency, expiry, replay, and cleanup |
| Query shape | Indexed keyset reads on completion time/ID; indexed last-goal lookup; no session detail in response | PostgreSQL query plans and response assertions |
| Goal write | One append and revision increment in one transaction; no historical goal rewrite | API transaction and concurrency tests |

Do not silently cap the historical streak. If the measured one-second target is missed, record the gap and mitigation in `quickstart.md` before release; optimize bounded queries without returning a partial result as final.

## Post-Design Constitution Check

| Principle | Design result |
|---|---|
| I. Code quality | PASS in design: goal events and source sessions remain authoritative; temporary continuation state has explicit lifecycle. |
| II. Tests prove behavior | PASS in design: mutation, continuation, time-zone, accessibility and end-to-end checks are enumerated; execution remains required. |
| III. Security by default | PASS for feature scope, subject to review: validated inputs and bounded opaque continuation state; existing deployment controls remain unverified. |
| IV. Consistent UX | PASS in design: loading/pending/error states preserve unrelated home interactions and progress values remain accessible. |
| V. Performance | PASS in design, subject to measurement: finite per-request bounds and the same all-100-under-one-second criterion as the specification. |

No constitution exception is requested.

## Complexity Tracking

Goal events preserve immutable time-zone-specific historical outcomes. The revision fence and expiring continuation state are required to bound work while computing an exact, fresh streak from arbitrarily long history. They do not replace sessions as the source of truth.
