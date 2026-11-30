---

description: "Task list for post-workout summary and personal records"

---

# Tasks: Post-Workout Summary and Personal Records

**Input**: Design documents from `/specs/037-workout-summary-records/`

**Prerequisites**: `plan.md`, `spec.md`, `research.md`, `data-model.md`, `contracts/`, and `quickstart.md`

**Tests**: Tests are required by `FR-011` in `spec.md` and the repository constitution. Add focused unit, API integration, and Playwright coverage before implementing each story's behavior.

**Organization**: Tasks are grouped by user story so the P1 summary can be delivered first, followed by personal records and responsive/accessibility polish.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Tasks can run in parallel because they touch different files and have no dependency on unfinished work.
- **[Story]**: User-story label required on every story task.
- Every task names the file path(s) it changes.

## Path Conventions

- Existing web app projects are under `src/`.
- Feature design and implementation validation live under `specs/037-workout-summary-records/`.

## Phase 1: Setup

**Purpose**: Project initialization and shared infrastructure.

No setup task is required: the existing .NET, TypeScript, PostgreSQL, and Playwright projects already support this feature. No new dependency or project is planned.

---

## Phase 2: Foundational

**Purpose**: Blocking prerequisites required before user-story work.

The existing session-detail endpoint and completion flow are sufficient for US1. US2 requires indexed derived facts and a migration/backfill so all-history record comparisons do not scan history on every detail read. The separate previous-performance lookup remains capped at 200 earlier same-workout sessions.

---

## Phase 3: User Story 1 - Review completed workout results (Priority: P1) — MVP

**Goal**: Show the saved workout's name/date and available results with exercise, set, rep, and weight-moved totals immediately after completion.

**Independent Test**: Complete a workout with a known set count and numeric weights, save it, and verify that the existing session-detail page shows the correct summary. Repeat with missing weights and a legacy session without a set count; unavailable data must not be presented as zero.

### Tests for User Story 1

- [X] T001 [P] [US1] Add unit tests for three- and five-set calculations, exercise/set/rep counts, decimal weight totals, and complete/partial/unavailable states in `src/WorkoutTracker.UnitTests/Api/WorkoutSummaryCalculatorTests.cs`; use the canonical `WorkoutSession.Sets` and `LoggedExercise.LoggedWeight` rules in `specs/037-workout-summary-records/data-model.md`.
- [X] T002 [P] [US1] Extend `GET /api/sessions/{sessionId}` integration coverage for workout name/date, available exercise results, summary values, missing weights, and nullable legacy sets in `src/WorkoutTracker.UnitTests/Api/SessionApiTests.cs`; use `WorkoutSession.Sets` and `LoggedExercise.LoggedWeight` from `specs/037-workout-summary-records/data-model.md`.
- [X] T003 [P] [US1] Add a Playwright save-to-summary test and the corresponding summary response fixture in `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs` and `src/WorkoutTracker.E2ETests/Infrastructure/WebAppFixture.cs`.

### Implementation for User Story 1

- [X] T004 [US1] Implement pure summary calculations and typed derived result states in `src/WorkoutTracker.Api/WorkoutSummaryCalculator.cs` using `WorkoutSession.Sets` and `LoggedExercise.LoggedWeight` as defined in `specs/037-workout-summary-records/data-model.md`; preserve decimal precision and never treat missing values as zero.
- [X] T005 [US1] Extend `SessionDetailResponseBuilder` in `src/WorkoutTracker.Api/Program.cs` to include the calculated summary on the existing session-detail response using only the current session's saved exercise results and the canonical `WorkoutSession.Sets` and `LoggedExercise.LoggedWeight` definitions in `specs/037-workout-summary-records/data-model.md`.
- [X] T006 [P] [US1] Add a completion-context query flag to both successful completion navigation paths in `src/WorkoutTracker.Web/wwwroot/ts/pages/active-session.ts`, including pending-completion retry, without changing receipt/retry behavior.
- [X] T007 [US1] Render workout metadata, summary metrics, and complete/partial/unavailable weight states above the exercise table in `src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts` and `src/WorkoutTracker.Web/wwwroot/css/styles.css`; announce the completion message only for the successful completion context.

**Checkpoint**: A saved workout opens its existing detail page with correct totals; incomplete and legacy values are clearly identified.

---

## Phase 4: User Story 2 - Celebrate personal records (Priority: P2)

**Goal**: Identify exercise records across workouts and total-weight records only within the same planned workout.

**Independent Test**: Compare sessions with known exercise weights and workout totals. Verify a stronger exercise result in a different workout is recognized, while a larger total from another workout is ignored. Missing or incomparable history must not produce an unsupported record.

### Tests for User Story 2

- [X] T008 [P] [US2] Add unit tests for first and improved exercise records, strict ties, unrelated exercise IDs, malformed historical weights, same-workout total comparisons, and incomplete comparisons in `src/WorkoutTracker.UnitTests/Api/WorkoutRecordCalculatorTests.cs`; cite `LoggedExercise.ExerciseId`, `LoggedExercise.LoggedWeight`, `WorkoutSession.PlannedWorkoutId`, and `WorkoutSession.Sets` from `specs/037-workout-summary-records/data-model.md`.
- [X] T009 [P] [US2] Extend `src/WorkoutTracker.UnitTests/Api/SessionApiTests.cs` to verify cross-workout exercise record lookup, same-workout-only total comparisons, incomplete historical totals, no unrelated prior-session records returned, event-time snapshot behavior, concurrent completions, and head/projection freshness after create/edit/delete and idempotent backfill; include deleting a current maximum and cite the canonical source fields in `specs/037-workout-summary-records/data-model.md`.
- [X] T010 [P] [US2] Add Playwright scenarios for an exercise record set in a different workout, a larger unrelated workout total, and a same-workout total record in `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs` and `src/WorkoutTracker.E2ETests/Infrastructure/WebAppFixture.cs`.

### Implementation for User Story 2

- [X] T011 [US2] Add per-session exercise/workout record projections, per-key record heads, supporting indexes, and an idempotent bounded-batch chronological backfill migration in `src/WorkoutTracker.Infrastructure/Data/Models/`, `src/WorkoutTracker.Infrastructure/Data/WorkoutTrackerDbContext.cs`, and `src/WorkoutTracker.Infrastructure/Data/Migrations/`; preserve numeric, missing, malformed, complete, and incomplete states from the canonical `data-model.md`.
- [X] T012 [US2] Maintain projections and heads transactionally with workout completion and session edit/delete in `src/WorkoutTracker.Api/Program.cs`; serialize concurrent updates to shared heads using deterministic lock order, repair a removed head maximum with an indexed top-value lookup, retain planned-workout total snapshots when source sessions are detached, and preserve the existing completion receipt/retry behavior.
- [X] T013 [US2] Integrate record calculations in `src/WorkoutTracker.Api/Program.cs` and `src/WorkoutTracker.Api/WorkoutSummaryCalculator.cs` using only the requested session's projections for detail record states and per-key heads for new completions; store record outcomes as event-time snapshots and update heads atomically. Preserve the separate existing previous-performance query, capped at 200 same-workout sessions.
- [X] T014 [US2] Render explicit same-workout total-record text, including unavailable comparison states, in `src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts`; do not render exercise-record callouts, rely on color alone, or announce a record when the API marks it unavailable.

**Checkpoint**: Record comparisons span all prior results for the same exercise, stay scoped to the same workout for totals, and safely handle incomplete history.

---

## Phase 5: User Story 3 - Read the summary on any device (Priority: P2)

**Goal**: Keep key results usable on narrow screens and make completion and record information accessible without color dependence.

**Independent Test**: At a 320 CSS-pixel viewport, inspect the summary without horizontal scrolling; use keyboard and screen-reader access to confirm labels, values, and record messages are understandable.

### Tests for User Story 3

- [X] T015 [US3] Add Playwright checks for 320-pixel summary layout, visible keyboard focus, polite completion announcement, and text-identifiable record messages in `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs`.

### Implementation for User Story 3

- [X] T016 [US3] Implement summary-card-width-responsive metric columns (one, two, or four), prevent mid-word label wrapping, and preserve semantic/color-independent summary announcements in `src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts` and `src/WorkoutTracker.Web/wwwroot/css/styles.css`; retain existing exercise-table overflow behavior.

**Checkpoint**: Users can understand key metrics and records on mobile and with assistive technology.

---

## Phase 6: Polish & Cross-Cutting Validation

**Purpose**: Verify shared quality gates, security scope, accessibility, and the required performance budget.

- [ ] T017 Run the automated commands and 1,000-session/100-trial performance verification in `specs/037-workout-summary-records/quickstart.md`; verify at least 95 trials show the correct summary within 2 seconds, no extra request was introduced, indexed record lookups pass the 1k/10k/100k query-plan gate, and the bounded previous-performance query is measured separately. Confirm the API returns no unrelated prior-session records and record labels remain accessible. Record outcomes and mitigations in the quickstart. Performance/query-plan measurement and normal-startup verification remain open.
- [X] T018 [US3] Highlight the total-weight metric card and its value/label in gold for new workout-total records in both themes, retain the text record announcement, and verify state/color contrast in `src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts`, `src/WorkoutTracker.Web/wwwroot/css/styles.css`, and `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs`.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No tasks; existing projects and tools are already configured.
- **Foundational (Phase 2)**: No US1 prerequisite. The US2 projection migration and fact lifecycle tasks (T011-T012) must complete before bounded record lookups.
- **User Stories (Phases 3–5)**: US1 is the MVP. US2 adds indexed record facts and extends the summary response/page. US3 validates and polishes the combined summary and record experience.
- **Polish (Phase 6)**: Depends on all three user stories and the indexed fact lifecycle.

### User Story Dependencies

- **US1 (P1)**: Can start immediately; no new shared infrastructure is needed.
- **US2 (P2)**: Follows US1 because it extends the same response and detail page. T011-T013 provide the indexed record facts, transactional lifecycle, and bounded lookup before the UI consumes record states.
- **US3 (P2)**: Follows the summary and record UI so responsive and accessibility checks cover the complete experience.

### Within Each User Story

- Add focused tests before implementation and verify they fail for the missing behavior.
- Complete API calculations and response integration before rendering dependent response fields.
- Keep the successful completion route and pending retry behavior covered.
- Run the story's focused tests at its checkpoint before proceeding.

### Parallel Opportunities

- **US1**: T001, T002, and T003 can run in parallel because they touch separate unit, API, and E2E files. T006 can run alongside backend implementation tasks because it only changes `active-session.ts`.
- **US2**: T008, T009, and T010 can run in parallel across unit, API, and E2E test files. After tests, T011 adds the fact schema/backfill, T012 maintains facts transactionally, T013 implements indexed reads, and T014 renders the response.
- **US3**: T015 must be written before T016; the test and UI implementation touch different files but are deliberately ordered test-first.

---

## Parallel Examples

### User Story 1

```text
Run together:
T001 summary calculator unit tests
T002 session-detail API integration tests
T003 post-save Playwright summary test and fixture

Once tests are in place, T006 completion navigation can proceed alongside T004/T005 backend work.
```

### User Story 2

```text
Run together:
T008 record calculation unit tests
T009 record-scope API tests
T010 personal-record Playwright scenarios and fixture

Then implement in order:
T011 indexed fact schema and bounded backfill
T012 transactional fact maintenance
T013 bounded indexed record lookups
T014 record UI
```

### User Story 3

```text
Run T015 responsive/accessibility Playwright tests first.
After the failing tests are established, implement T016.
```

---

## Implementation Strategy

### MVP First (User Story 1)

1. Add calculation, API, and save-to-summary tests (T001–T003).
2. Implement summary calculation, response integration, and completion announcement (T004–T007).
3. Validate the P1 checkpoint independently with exact arithmetic and missing-data cases.

### Incremental Delivery

1. Deliver US1 summary metrics and legacy handling.
2. Add US2 all-history exercise records and same-workout total records.
3. Add US3 narrow-screen and accessibility behavior.
4. Run all validation and the performance gate in T017.

### Notes

- `[P]` tasks use separate files and have no dependencies on unfinished tasks.
- `[US1]`, `[US2]`, and `[US3]` map to the user stories in `spec.md`.
- T011 adds only derived record facts, indexes, and a migration; source workout records remain authoritative.
- Keep test coverage focused on the required behavior and preserve existing completion idempotency/retry behavior.
