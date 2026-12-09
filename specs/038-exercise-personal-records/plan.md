# Implementation Plan: Celebrate Exercise Personal Records

**Branch**: `038-exercise-personal-records` | **Date**: 2026-11-30 | **Spec**: [spec.md](./spec.md)

**Input**: Feature specification from `/specs/038-exercise-personal-records/spec.md` (Issue #194)

## Summary

Extend the existing completed-session experience to show an accessible trophy beside each recorded exercise weight that establishes a personal record, and play a brief confetti animation when a completed-session page containing an exercise PR is opened. Reuse the current session-detail route, record projections, theme, and E2E suite, adding an exact row-level `isRecordWeight` response value. Respect reduced-motion preferences and replay the celebration on every visit. On historical edits or deletes, enqueue only affected exercise histories for durable chronological reclassification in bounded background transactions; affected statuses remain unavailable until the work completes. Reconcile pre-existing histories through an idempotent rollout scan. Keep workout-total record behavior from feature 037 unchanged.

## Technical Context

**Language/Version**: C# on .NET 10; vanilla TypeScript ~7.0.2; CSS

**Primary Dependencies**: Existing ASP.NET Core minimal API, EF Core/Npgsql, existing session-detail page and theme CSS, xUnit, Vitest, and Playwright. No new runtime dependency.

**Storage**: Reuse `ExerciseRecordProjection` contributions, comparison fields, record weight, and status; source sessions remain authoritative. Add durable per-exercise reclassification jobs and singleton initial-reconciliation state, including cursor/generation data and indexes, through an additive migration.

**Testing**: Focused API/unit tests through `WorkoutTracker.UnitTests`, frontend build and Vitest, and focused Playwright coverage in `WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs`.

**Target Platform**: Existing responsive web application and .NET API.

**Project Type**: Web application.

**Performance Goals**: In at least 95% of supported-device checks, PR trophies and permitted confetti are visible within 1 second after session-detail content becomes available. Add zero browser requests. Session-detail PR reads remain keyed to the requested session. Reclassification processes no more than 250 exercise-session projections per database transaction; mutation requests enqueue affected exercise IDs without scanning their full histories.

**Constraints**: Preserve the current completion route, save/retry flow, API access scope, exercise table semantics, and existing workout-total record behavior. Extend the session-detail response additively with row-specific `isRecordWeight`. Do not compare different exercises. Missing values are skipped; malformed nonempty values must make affected comparisons unavailable. Pending or partially recalculated statuses must never produce a PR badge or confetti. The animation must be decorative, short-lived, pointer-transparent, and absent when reduced motion is enabled.

**Scale/Scope**: Extend existing record recalculation and presentation paths plus focused tests. No new route, runtime dependency, project, or source-of-truth data model.

## Constitution Check — Pre-Research

| Principle | Gate and evidence planned | Status |
|---|---|---|
| I. Code quality | Extend `WorkoutRecordFactManager`, the typed session-detail rendering path, and existing `session-detail__*` CSS; avoid new abstractions or duplicated record logic. | PASS, subject to review |
| II. Tests prove behavior | Cover critical chronological classification logic with unit tests, persisted record status after edits/deletes and rollout reconciliation with API tests, duplicate-row matching, browser badges/repeat visits, and reduced-motion behavior. | PASS, subject to tests |
| III. Security by default | Keep existing session scope and parameterized EF queries; use existing safe text rendering for names and no external scripts or services. | PASS for this scope |
| IV. Consistent UX | Keep the trophy next to the corresponding exercise weight and provide a "Personal record" accessible name and tooltip. Confetti must not shift layout, capture input, or be announced to assistive technology. | PASS, subject to verification |
| V. Performance | Add no network request or runtime dependency; keep detail reads session-keyed; enqueue mutations without history-sized transaction work; cap worker batches at 250 projections per transaction and measure the stated user-facing target. | PASS in design, subject to measurement |

No pre-research gate failure or unresolved product clarification is identified. The specification covers the comparison and motion-preference rules.

## Project Structure

### Documentation (this feature)

```text
specs/038-exercise-personal-records/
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

`tasks.md` is created later by `/speckit.tasks`, not by this plan.

### Source Code

```text
src/WorkoutTracker.Api/WorkoutRecordFactManager.cs
  # Process durable exercise reclassification jobs in chronological batches capped at 250 projections.

src/WorkoutTracker.Api/Program.cs
  # Enqueue affected exercise histories in existing edit/delete transactions;
  # gate pending exercise statuses and return row-specific isRecordWeight.

src/WorkoutTracker.Api/WorkoutRecordFactBackfiller.cs
  # Idempotently enqueue existing exercise histories for bounded rollout reconciliation.

src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts
  # Read exerciseRecord in the existing response type, render an accessible badge
  # beside each record-holding weight, and trigger confetti on qualifying page loads.

src/WorkoutTracker.Web/wwwroot/css/styles.css
  # Style the non-color-only PR badge and short-lived confetti overlay; honor reduced motion.

src/WorkoutTracker.UnitTests/Api/WorkoutRecordCalculatorTests.cs
  # Retain strict-greater-than, first-record, missing, and malformed-value coverage.

src/WorkoutTracker.UnitTests/Api/SessionApiTests.cs
  # Verify affected chronological PR statuses are recalculated after edits and deletes.

src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs
  # Verify the weight badge, celebration repeat behavior, and reduced-motion behavior.
```

**Structure Decision**: Preserve the existing `GET /api/sessions/{sessionId}` response and `/history/session?id=...` route. The API already returns `exerciseRecord` per exercise, and existing projections contain each session's candidate weight and record status. The browser currently omits this field from its TypeScript model and does not render exercise PR callouts. Use these existing data paths rather than creating a new endpoint or storing a client-side celebration flag.

## Phase 0: Research

Decisions and prior-spec findings are captured in [research.md](./research.md). Research reviewed the constitution, feature 037 plan and contracts, feature 033's browser-test approach, the API fact manager/calculator/backfiller, and current session-detail UI and tests.

Key findings:

1. Exercise and workout-total facts are already calculated and returned by the session-detail API.
2. The current UI intentionally highlights workout-total records only; exercise-record badges and celebration are new presentation behavior.
3. Session edits/deletes refresh current contributions and future-comparison heads, but leave existing exercise `RecordStatus` and `RecordWeight` snapshots unchanged. Issue #194 requires those exercise records to follow current history.
4. The record outcome can be recalculated from existing per-session/exercise projections ordered by `CompletedAt` and `WorkoutSessionId`; durable jobs and cursors bound transactions without adding a source-of-truth record or browser request.
5. Existing completed backfill state does not guarantee current exercise classifications after prior edits/deletes; an idempotent rollout reconciliation must run separately from the completed fact backfill.
6. The current workout-total record contract remains as defined in feature 037. This feature's badge, historical reclassification, and confetti are scoped to exercise PRs.
7. Native TypeScript and CSS are sufficient for a finite decorative animation; no animation package is warranted.

No `NEEDS CLARIFICATION` markers remain.

## Phase 1: Design Outputs

- [Data model](./data-model.md): Defines existing source and projection facts, chronological status refresh, and tie/missing/malformed behavior.
- [API contract](./contracts/api-contract.md): Documents the additive row-specific `isRecordWeight` value and pending/current-history status semantics.
- [UI contract](./contracts/ui-contract.md): Defines record badge, confetti trigger/replay, reduced motion, accessibility, and page states.
- [Quickstart](./quickstart.md): Gives focused build, unit/API, and Playwright validation commands and expected results.

## Implementation Sequence

1. Add durable per-exercise reclassification jobs and singleton rollout reconciliation state. Enqueue affected exercise IDs transactionally after edits/deletes; use a monotonically increasing generation so concurrent mutations invalidate stale cursors.
2. Process jobs in deterministic `(CompletedAt, WorkoutSessionId)` order, in transactions capped at 250 projections. Persist cursor and accumulated comparison state after each batch; keep statuses unavailable through the pending queue marker so no partial classifications are exposed. Retry interrupted jobs idempotently.
3. Extend the existing session-detail response additively with `isRecordWeight`, computed by exact decimal comparison of each logged row against its exercise `RecordWeight`; keep all equal maximum rows eligible and lower rows unbadged.
4. Render an accessible trophy only for `isRecordWeight`; never show it for pending, `not-record`, or `unavailable` states.
5. After the detail response is rendered, trigger a short confetti overlay only when at least one exercise record has status `record` and no reclassification is pending. Do not persist a "played" flag, so reloads/repeat visits celebrate again. Skip creation when `prefers-reduced-motion: reduce` is active and add a CSS reduced-motion fallback.
6. Add focused unit, API, and browser tests, then run the frontend and backend regression checks listed in [quickstart.md](./quickstart.md).

## Test Strategy

### Unit and API tests

- Retain calculator coverage for first valid results, strictly greater improvements, ties, missing values, malformed history, and multiple exercises.
- Verify editing the earliest highest result updates that session's displayed record weight/status and recalculates later sessions whose record status changes.
- Verify deleting an earlier maximum can promote a later session to a PR; deleting a later session must not change earlier classifications.
- Verify the same exercise is compared across workouts, while different exercises remain independent.
- Verify all affected projection updates and head updates commit or roll back together.
- Unit-test the critical chronological classifier, generation invalidation, cursor reset, and batch-boundary behavior.
- Verify edit/delete transactions enqueue work without scanning full affected histories; worker transactions process at most 250 projections and resume safely after interruption.
- Verify pre-existing stale histories are discovered and reconciled idempotently even when the legacy fact backfill is already marked complete.
- Verify pending exercises return `unavailable` until all batches finish, and a concurrent mutation prevents stale job completion.
- Keep workout-total record tests and their feature-037 semantics unchanged.

### Browser tests

- Open a session with an exercise PR and verify an accessible trophy appears beside the corresponding weight.
- Include duplicate rows for the same exercise with different weights; only row(s) equal to the record weight receive `isRecordWeight` and a badge.
- Open the same record page again and verify the celebration is triggered again, without duplicating or persisting an animation state.
- Open a session with no exercise PR and verify no badge or confetti appears; a workout-total record alone does not trigger this feature's celebration.
- Emulate reduced motion and verify the PR badge remains while the confetti overlay/animation is absent.
- Verify confetti is `aria-hidden`, non-interactive, finite, and does not create horizontal overflow or obscure essential controls.

### Regression gates

Run the frontend TypeScript build and Vitest suite, focused API/unit tests, and focused Playwright session-history tests. Preserve active-workout completion/retry, session editing, history, and workout-total summary behavior.

## Performance Budget and Measurement

| Budget | Target | Verification |
|---|---|---|
| PR and celebration availability | Visible within 1 second after session-detail content is available in at least 95% of supported-device checks | Playwright timing over representative record and non-record pages |
| Additional browser requests | 0 | Browser request audit; retain existing detail response |
| Session-detail record lookup | Only facts for the requested session; no all-history read on page open | API query inspection |
| Mutation request work | Enqueue affected exercise IDs only; do not scan exercise history in the session update/delete transaction | API test and query inspection |
| Reclassification transaction bound | At most 250 exercise-session projections per transaction | Unit/API batch-boundary test |
| Existing-history reconciliation | Idempotent discovery and reclassification in bounded batches; pending statuses remain unavailable until complete | Restart/retry API test with stale completed-backfill state |
| Animation lifecycle | Decorative particles are removed within 2 seconds and never intercept pointer/focus input | Playwright DOM and computed-style checks |

Use seeded histories of 1,000 sessions to measure reclassification and page rendering. Verify each worker transaction processes no more than 250 projections, pending statuses remain unavailable between batches, and mutation latency does not grow with full history length. For the status read, confirm the query remains keyed by session ID and checks pending state without scanning history. Record timing and row counts in the implementation validation; investigate any failure of the one-second user-facing target before release.

## Security and Privacy

The change introduces no new route, authorization rule, user input, third-party integration, or workout data exposure. Keep job enqueueing within the existing session transaction and worker queries parameterized. Continue rendering exercise names through existing escaping/text-safe patterns. Treat confetti as local decorative UI; do not send history, weight, or preference data to an external service.

## Post-Design Constitution Check

| Principle | Design result |
|---|---|
| I. Code quality | PASS: extends the existing record facts, detail response, and page; no new source-of-truth model or dependency. |
| II. Tests prove behavior | PASS in design: classifier unit tests, enqueue/reconciliation API tests, duplicate-row matching, repeat-visit, and reduced-motion browser cases are specified. Execution remains required before release. |
| III. Security by default | PASS: existing API scope and safe rendering remain; no new trust boundary or external service. |
| IV. Consistent UX | PASS: the accessible trophy sits with its weight, animation is decorative and repeatable, and reduced-motion users retain the record indicator. |
| V. Performance | PASS in design, subject to measurement: no new request, session-keyed detail facts, mutation-time enqueueing, a 250-projection transaction cap, and explicit rendering/animation budgets. |

No constitution exception is requested. Feature 037's workout-total record behavior remains unchanged; exercise PR statuses become current-history classifications after edits/deletes.

## Complexity Tracking

No new runtime dependency or source-of-truth workout model is introduced. Durable queue/reconciliation metadata and bounded chronological reclassification are required to keep displayed exercise records accurate without unbounded request transactions.
