# Implementation Plan: Post-Workout Summary and Personal Records

**Branch**: `037-celebratory-workout-summary` | **Date**: 2026-11-30 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/037-workout-summary-records/spec.md`

## Summary

After workout completion, the existing flow navigates to the saved session detail page. Its response and page include a workout summary calculated from saved set counts and exercise weights, plus personal-record results. Reuse the current detail route and history presentation. Normalized, indexed per-session record facts keep all-history record comparisons out of detail reads; source sessions remain authoritative and facts are updated transactionally. The existing previous-performance lookup is separate: it still reads up to 200 earlier sessions of the same workout to provide established exercise and session comparisons. The UI highlights the total-weight metric and its text in gold when that session sets a workout-total record.

## Technical Context

**Language/Version**: C# on .NET 10; TypeScript ~7.0.2.

**Primary Dependencies**: ASP.NET Core minimal APIs, EF Core/Npgsql, .NET Aspire, vanilla TypeScript and CSS, xUnit, Vitest, and Playwright. No new runtime dependency.

**Storage**: Existing PostgreSQL `workout_sessions` and `logged_exercises` remain the source of truth. Add indexed per-session record projections and per-exercise/per-workout record heads, with an idempotent, bounded-batch chronological backfill migration. `WorkoutSession.Sets` is nullable for legacy data; logged weight remains an optional string.

**Testing**: xUnit unit and API integration tests with PostgreSQL; Vitest for isolated frontend formatting/state behavior where useful; Playwright E2E for completion, responsive layout, and accessible record messaging.

**Target Platform**: Existing responsive web application and .NET API/Web deployment.

**Project Type**: Web application.

**Performance Goals**: In at least 95% of 100 representative completion trials against 1,000 historical sessions, the correct summary is visible within 2 seconds after save. Preserve existing request count. Record status reads are keyed to the requested session; the existing previous-performance feature independently reads up to 200 prior same-workout sessions. Completion writes update per-key record heads.

**Constraints**: Preserve the existing completion receipt/retry flow and session-detail route. A selected session set count applies to each saved exercise; logged weight is per set. Parse only usable numeric weights; never infer missing or malformed values. Exercise records compare the same exercise across workouts; total-weight records compare only the same planned workout. Existing chart and previous-session semantics remain unchanged. The summary uses a card-width-responsive metric grid (one, two, or four columns), prevents mid-word label wrapping, and highlights the total-weight metric in gold for a new workout-total record in both themes; its explicit record message remains.

**Scale/Scope**: Extend the existing session-detail response builder and page, add focused summary calculation and API/UI tests, and update the E2E mock if required. Add only the derived history facts, their indexes, and migration/backfill needed for bounded record lookups; no new route, project, or runtime dependency.

## Constitution Check — Pre-Research

| Principle | Gate and evidence planned | Status |
|---|---|---|
| I. Code quality | Follow the existing `SessionDetailResponseBuilder`, typed response, strict TypeScript page, and BEM styling patterns. Keep summary derivation cohesive and avoid duplicating the current session-detail flow. | PASS, subject to review |
| II. Tests prove behavior | Add focused calculation tests, API integration coverage for actual persisted values and cross-workout comparisons, and browser coverage for the post-save summary and accessible responsive rendering. | PASS, subject to tests |
| III. Security by default | Keep the existing session-detail access path and data scope. Use filtered EF projections, preserve safe text rendering, add no input endpoint, identity model, external service, or secret. | PASS for this scope; existing deployment access controls are unchanged and not verified by this plan |
| IV. Consistent UX | Extend the existing detail page and theme tokens; define loading, error, empty, unavailable, partial-total, and record states. Communicate record status in text and verify keyboard/screen-reader and narrow-screen use. | PASS, subject to verification |
| V. Performance | Keep the existing network request count; query normalized, indexed facts for the current exercise IDs and workout identity, return only bounded aggregate results, and inspect query plans at increasing history sizes. | PASS in design, subject to measurement |

No pre-research gate failure or unresolved requirement is identified. The summary and record rules derive from the existing session and logged-exercise model; exact legacy-value behavior is specified in [research.md](./research.md).

## Project Structure

### Documentation

```text
specs/037-workout-summary-records/
├── spec.md
├── plan.md
├── research.md
├── data-model.md
├── contracts/
│   ├── api-contract.md
│   └── ui-contract.md
├── quickstart.md
└── checklists/
    └── requirements.md
```

`tasks.md` is a later `/speckit.tasks` output and is not created by this plan.

### Source Code

```text
src/WorkoutTracker.Api/Program.cs
  # Extend SessionDetailResponseBuilder and query indexed record facts.

src/WorkoutTracker.Infrastructure/Data/Models/
  # Add per-session record projections and per-exercise/per-workout heads.

src/WorkoutTracker.Infrastructure/Data/Migrations/
  # Add indexed projection/head tables and an idempotent batched history backfill.

src/WorkoutTracker.Api/WorkoutSummaryCalculator.cs
  # Calculate summary metrics and exercise/workout record states from projections.

src/WorkoutTracker.Web/wwwroot/ts/pages/active-session.ts
  # Mark the successful completion navigation so the detail page can announce completion.

src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts
  # Render summary metrics, exercise records, and same-workout total records.

src/WorkoutTracker.Web/wwwroot/css/styles.css
  # Add responsive summary and record styles using existing theme tokens.

src/WorkoutTracker.UnitTests/Api/
  # Add focused summary/record calculation tests; extend SessionApiTests.cs for response behavior.

src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs
  # Cover successful completion-to-summary, accessible records, and mobile layout.

src/WorkoutTracker.E2ETests/Infrastructure/WebAppFixture.cs
  # Update session-detail response data in the test API mock where needed.
```

**Structure Decision**: Preserve the existing .NET Aspire projects and the `history/session` page. The current successful completion flow already navigates to that page, and its GET response already includes the workout, date, and exercise details. Add derived summary data to that response rather than introducing a summary endpoint or additional request. Per-session record projections capture record state as of that session's completion; per-key heads answer later completions without history reads. Both are derived indexes, not a second source of truth, and can be rebuilt from source records. The completion navigation may carry a query flag solely to distinguish the immediate success announcement from historical detail views.

## Phase 0: Research

Decisions and alternatives are recorded in [research.md](./research.md). Research used the current feature spec, the repository constitution, existing API/UI implementation, and prior plans 014, 032, and 036. All technology choices and data relationships are resolved; no external dependency research or unresolved clarification is needed.

## Phase 1: Design Outputs

- [Data model](./data-model.md): Existing source records, derived totals, completeness, and personal-record comparison rules.
- [API contract](./contracts/api-contract.md): Additive summary data on the existing session-detail response, including unavailable and record states.
- [UI contract](./contracts/ui-contract.md): Completion announcement, metrics, personal-record messages, responsive and accessible states.
- [Quickstart](./quickstart.md): Local prerequisites, focused automated checks, browser scenarios, and measurable performance validation.

## Test Strategy

### Calculation and unit tests

Cover 3- and 5-set calculations; multiple exercises; total reps; full, partial, missing, and malformed weights; nullable legacy sets; exact decimal totals; strict record improvements and ties; the same exercise in different workouts; same-workout total comparison; and incomplete history that prevents a reliable total record. Include a history entry beyond the existing 200-session comparison window to prove personal records are not silently constrained by that UI-oriented cap.

### API integration tests

Extend `SessionApiTests.cs` to persist and read a completed session through `GET /api/sessions/{sessionId}`. Assert summary counts and totals, exercise record scope across distinct workouts, same-workout total scope, legacy nulls, incomplete comparisons, projection creation/backfill, event-time snapshot behavior, concurrent head updates, and head freshness after session edits/deletes. Existing completion POST and receipt/retry behavior must remain unchanged.

### Browser tests

Extend `WorkoutHistoryTests.cs` to complete and save a workout, verify navigation to its detail page and the visible summary, and assert record labels are textually understandable. Cover a narrow viewport and keyboard/screen-reader semantics. Update the E2E fixture's mocked session-detail payload to represent complete, partial, unavailable, and record states.

### Regression gates

Run the Web TypeScript build and Vitest suite, focused API/unit tests, and focused Playwright tests. Keep all existing active-workout completion, retry, history, and session-detail tests passing.

## Performance Budget and Measurement

| Budget | Target | Verification |
|---|---|---|
| Completion-to-summary latency | Correct summary visible within 2 seconds in at least 95 of 100 trials | Playwright against the normal Web/API/PostgreSQL stack |
| Network requests | No additional request beyond the existing save and session-detail/chart flow | Browser request audit |
| Historical reads | Record status uses only the requested session's per-session projections. The existing previous-performance selector separately reads at most 200 earlier sessions for the same workout; no all-history record scan is permitted | API query inspection and PostgreSQL query-plan checks |
| Record-head maintenance | Update only the current session's per-exercise and workout contributions; when a deleted/edited contribution held a head maximum, use an indexed top-value lookup to replace it | API write-path inspection and PostgreSQL query-plan checks |
| Query shape | Return at most one projection per distinct exercise plus one workout-total projection; head lookups are keyed by current exercise IDs and planned workout ID | Inspect `EXPLAIN (ANALYZE, BUFFERS)` at 1,000, 10,000, and 100,000 historical sessions |
| Correctness at scale | Totals and record states remain correct with 1,000 prior completed sessions and remain queryable at larger history sizes | Seeded API/browser scenarios; compare displayed results with fixture source data |

The required all-history record comparisons are not subject to the existing 200-session latest-usable previous-data cap. Record projections on session detail are keyed to the requested session; the endpoint also retains the established previous-performance query, which reads at most 200 earlier sessions of the same workout and selects prior comparison fields. This is a bounded legacy query, not an all-history record calculation. On completion, read the per-exercise/per-workout heads, store the new session's record outcomes as an event-time snapshot, and update the heads in the same transaction. Serialize concurrent updates to shared heads in a transaction, locking keys in deterministic order so simultaneous completions cannot claim records from stale head values. Maintain indexed per-session contributions so edits/deletes can repair only affected heads; a replacement maximum must be obtained with an indexed top-value lookup, not a historical scan. Store valid weights as numeric values alongside missing/malformed status, and preserve incomplete/malformed counters in the heads. Backfill projections chronologically in idempotent bounded batches before enabling record results. Historical record messages remain snapshots of what was known at completion; later edits/deletes update current heads for future completions but do not retroactively rewrite past outcomes. A planned-workout deletion detaches source sessions but retains its event-time total projections, avoiding a history-wide cascade. Verify query plans and bounded write operations at all three seeded history sizes.

## Security and Privacy

This feature reads the same completed session history as existing history/detail pages and introduces no new authorization or sharing behavior. Keep the existing API access scope unchanged, use parameterized EF queries, avoid returning unrelated history data, do not log workout values, and render exercise/workout names using the existing escaping or text-only DOM APIs. This plan does not assert that the existing deployment provides SSO or user-level isolation.

## Post-Design Constitution Check

| Principle | Design result |
|---|---|
| I. Code quality | PASS: extends one existing detail response/page and reuses established route, styling, and test fixtures; adds only dedicated projection/head models required for record calculations and bounded history work. |
| II. Tests prove behavior | PASS in design: unit calculations, persisted API behavior, successful save-to-summary E2E, legacy data, record scope, accessibility, and responsive layout are covered. Execution is required before release. |
| III. Security by default | PASS for feature scope: history access remains unchanged, historical facts are filtered/projected, and no new input or external trust boundary is introduced. Existing deployment access controls remain unverified. |
| IV. Consistent UX | PASS in design: summary is part of the existing detail page and uses its layout/theme conventions, explicit unavailable/partial states, text record labels, and narrow-screen behavior. |
| V. Performance | PASS in design, not yet measured: no new request, session-keyed record reads, indexed per-key heads, bounded head repair, a 95%-within-2-second measurement, and query-plan checks at up to 100,000 historical sessions are specified. |

No constitution exception is requested. Performance remains an implementation-time release gate, not a result claimed by this plan.

## Implementation Status

The summary, record projections/heads, lifecycle maintenance, responsive UI, completion announcement, and gold new-record metric highlight are implemented. The current UI selects one, two, or four metric columns based on the summary card's own width; record state is communicated by the existing text message as well as the gold card. The bounded 200-session previous-performance query remains in the session-detail endpoint. The 1,000-session/100-trial latency target and 1k/10k/100k query-plan checks have not been measured. Normal startup with Aspire's default Npgsql retry strategy also remains unverified because the backfiller's explicit transaction is incompatible with that strategy; the preview used the local retry-disable workaround. See [quickstart.md](./quickstart.md) for the current validation record and release gaps.

## Complexity Tracking

Derived per-session projections, per-key record heads, indexes, and a migration/backfill are added to bound request-time history work. No new project, runtime dependency, or endpoint is proposed. No constitution exception is requested.
