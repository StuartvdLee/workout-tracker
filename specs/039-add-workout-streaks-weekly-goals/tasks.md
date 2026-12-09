---
description: "Implementation tasks for workout streaks and weekly goals"
---

# Tasks: Workout Streaks and Weekly Goals

**Input**: `spec.md`, `plan.md`, `research.md`, `data-model.md`, `contracts/`, and `quickstart.md` in `specs/039-add-workout-streaks-weekly-goals/`.

**Tests**: Write focused behavioral tests before implementation and verify they fail for the intended missing behavior. `[P]` indicates independent work in different files after its prerequisites.

## Phase 1: Setup

- [X] T001 Verify existing frontend scripts in `src/WorkoutTracker.Web/package.json`, PostgreSQL test setup in `src/WorkoutTracker.UnitTests/Infrastructure/ApiFixture.cs`, and browser fixture in `src/WorkoutTracker.E2ETests/Infrastructure/WebAppFixture.cs` against `specs/039-add-workout-streaks-weekly-goals/quickstart.md`

## Phase 2: Foundational

- [X] T002 [P] Create immutable goal-event, singleton revision, and expiring continuation entities in `src/WorkoutTracker.Infrastructure/Data/Models/` using `specs/039-add-workout-streaks-weekly-goals/data-model.md` definitions `WeeklyWorkoutGoalChange.Revision`, `WeeklyWorkoutGoalChange.ChangedAt`, and `WeeklyWorkoutGoalChange.Goal`, plus the documented revision and continuation invariants
- [X] T003 Configure those entities, goal range constraint, event ordering and expiration indexes in `src/WorkoutTracker.Infrastructure/Data/WorkoutTrackerDbContext.cs`; generate an additive EF migration and snapshot in `src/WorkoutTracker.Infrastructure/Data/Migrations/` using `specs/039-add-workout-streaks-weekly-goals/data-model.md`
- [X] T004 Reset goal events, revision, and continuation state in `src/WorkoutTracker.UnitTests/Infrastructure/ApiFixture.cs` so PostgreSQL tests remain isolated
- [X] T005 [P] Add resettable complete/pending/expired/failure weekly-goal mock responses and goal-save behavior in `src/WorkoutTracker.E2ETests/Infrastructure/WebAppFixture.cs` per `specs/039-add-workout-streaks-weekly-goals/contracts/api-contract.md`
- [X] T006 Add integration tests in `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs` for transactional revision increments on session creation, supported edit, and deletion, rollback, and idempotent completion-receipt retry
- [X] T007 Increment the singleton revision in the existing successful completion, edit, and deletion transactions in `src/WorkoutTracker.Api/Program.cs`; preserve receipt/retry behavior and do not increment for rejected or duplicate writes

**Checkpoint**: Goal events and bounded-calculation state can be persisted; source mutations are revision-fenced.

## Phase 3: User Story 1 — Set and track a weekly goal (Priority: P1)

**Independent Test**: Save and reload a valid goal, complete distinct sessions on the same day, and verify current-week count, accessible progress, and invalid input handling.

### Tests

- [X] T008 [P] [US1] Add local-week and DST tests in `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalCalculatorTests.cs`, and same-day session, goal bounds, over-goal, and event-cutoff tests in `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs`
- [X] T009 [P] [US1] Add goal GET/PUT integration tests in `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs` for default, endpoints 1 and 2,147,483,647, invalid values, atomic goal-event/revision updates, append-only event ordering, time-zone validation, and response contract in `specs/039-add-workout-streaks-weekly-goals/contracts/api-contract.md`
- [X] T010 [P] [US1] Add weekly goal page tests in `src/WorkoutTracker.E2ETests/E2E/HomeLandingPageRegressionTests.cs` for goal editing/reload, invalid feedback, pending continuation, exact progress, over-goal accessible text/value, active-draft exclusion, and failures isolated from home controls

### Implementation

- [X] T011 [US1] Implement local-week boundaries in `src/WorkoutTracker.Api/WeeklyWorkoutGoalCalculator.cs` and current progress and event selection in `src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs` using the definitions in `specs/039-add-workout-streaks-weekly-goals/data-model.md`
- [X] T012 [US1] Implement append-only goal PUT and the complete weekly GET contract in `src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs`: validate bounds and zones, serialize event time/revision, calculate exact streak, and return bounded `202 pending` or `200 complete` per `specs/039-add-workout-streaks-weekly-goals/contracts/api-contract.md`
- [X] T013 [US1] Implement indexed keyset batch processing and server continuation state in `src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs`, enforcing the per-request caps, revision/zone/week fencing, replay safety, five-minute expiry, 20-job cap, and bounded cleanup defined in `specs/039-add-workout-streaks-weekly-goals/data-model.md`
- [X] T014 [P] [US1] Add status-preserving weekly GET/PUT proxy routes in `src/WorkoutTracker.Web/Program.cs` per `specs/039-add-workout-streaks-weekly-goals/contracts/api-contract.md`
- [X] T015 [P] [US1] Add responsive, theme-aware weekly goal page, progress, input, pending, and error styles in `src/WorkoutTracker.Web/wwwroot/css/styles.css` per `specs/039-add-workout-streaks-weekly-goals/contracts/ui-contract.md`
- [X] T016 [US1] Implement goal page, continuation handling with at most two automatic restarts per load/save, validation, save/reload, and retry states in `src/WorkoutTracker.Web/wwwroot/ts/pages/weekly-goal.ts`; clamp semantic progress to the goal while preserving actual count in visible and accessible text
- [X] T017 [US1] Run the US1 unit/API and browser checks in `specs/039-add-workout-streaks-weekly-goals/quickstart.md`, preserving workout selection and draft behavior

**Checkpoint**: Current goal and progress work independently; the API already returns a correct streak or an explicit pending state, though streak presentation is US2.

## Phase 4: User Story 2 — Understand completed-week consistency (Priority: P2)

**Independent Test**: Seed two qualifying completed weeks and an earlier missed week; verify a streak of two distinct from current-week progress.

### Tests

- [X] T018 [P] [US2] Test Monday transitions and DST in `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalCalculatorTests.cs`, and qualifying/missed/empty weeks, current-week exclusion, and zone-specific immutable goal cutoffs in `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs`
- [ ] T019 [P] [US2] Extend `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs` for more than 512 sessions in one week, more than 52 qualifying weeks, exact non-truncated continuation results, per-request caps, and a switch across a Monday boundary followed by return to the original zone
- [X] T020 [P] [US2] Extend `src/WorkoutTracker.E2ETests/E2E/HomeLandingPageRegressionTests.cs` for separate streak/current-week labels, achieved goals, pending state, responsive layout, keyboard access, and valid progress semantics

### Implementation

- [X] T021 [US2] Complete and harden streak/week cutoff logic in `src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs` per `CompletedWeekStreak` in `specs/039-add-workout-streaks-weekly-goals/data-model.md`; preserve exact results across batch boundaries
- [X] T022 [US2] Display the complete streak separately in `src/WorkoutTracker.Web/wwwroot/ts/pages/weekly-goal.ts`, retaining an explicit pending state until `src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs` returns an exact result
- [X] T023 [US2] Run the US2 calculation, API, and browser checks from `specs/039-add-workout-streaks-weekly-goals/quickstart.md`, including the cross-time-zone goal-history scenario

**Checkpoint**: An exact completed-week streak is displayed separately and old zone-specific goals do not change after a later goal update.

## Phase 5: User Story 3 — Keep progress accurate as history changes (Priority: P3)

**Independent Test**: Edit supported session details, delete a session, and change a goal; verify exact fresh counts and applicable historical goals.

### Tests

- [X] T024 [P] [US3] Extend `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs` for goal-event tie order, inherited default, current-week changes, empty history, and preserved completed-week goals
- [X] T025 [P] [US3] Extend `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs` to exercise supported session edits, deletes, creations, goal writes, and mutation/week rollover between batches; verify revision changes restart stale calculations and edit preserves the original session count
- [X] T026 [P] [US3] Extend `src/WorkoutTracker.E2ETests/E2E/HomeLandingPageRegressionTests.cs` for refreshed summaries on weekly goal page re-entry and after goal saves, bounded restart/error feedback, and unaffected form/draft controls
- [X] T027 [US3] Test malformed, expired, cross-zone, duplicate, replayed, and concurrent continuation requests plus 20-job cap and bounded cleanup in `src/WorkoutTracker.UnitTests/Api/WeeklyWorkoutGoalApiTests.cs`

### Implementation

- [X] T028 [US3] Ensure `src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs` validates revision and week under the shared lock for every batch, serializes concurrent token use, invalidates mutations atomically, and never returns partial/stale state as complete
- [X] T029 [US3] Ensure `src/WorkoutTracker.Web/wwwroot/ts/pages/weekly-goal.ts` starts a fresh calculation after successful goal updates and page re-entry, bounds automatic restarts, and exposes retry instead of stale or success-shaped fallback data
- [X] T030 [US3] Run supported edit/delete, goal-history, continuation race, and empty-history checks in `specs/039-add-workout-streaks-weekly-goals/quickstart.md`; do not add unsupported completion-date or status editing

## Phase 6: Polish & Cross-Cutting Concerns

- [X] T031 [P] Update `README.md` with goal bounds, local-week and zone-specific history rules, pending calculation behavior, and distinction between current progress and completed-week streak
- [ ] T032 [P] Request the SE: Security agent review of input validation, continuation limits, transaction fencing, safe rendering, and the existing single-user access scope in `src/WorkoutTracker.Api/WeeklyWorkoutGoalEndpoints.cs`, `src/WorkoutTracker.Web/Program.cs`, and `src/WorkoutTracker.Web/wwwroot/ts/pages/weekly-goal.ts`; address applicable findings
- [ ] T033 Validate accessible labels, clamped semantic progress, keyboard and responsive behavior, pending/error states, and the five-second comprehension criterion; record evidence and unverified items in `specs/039-add-workout-streaks-weekly-goals/quickstart.md`
- [ ] T034 Measure 100 real-stack loads from weekly goal page availability with up to five years, 1,000 sessions, and 260 goal events; require **all 100 under 1,000 ms**, report p95 only diagnostically, and inspect batch bounds/query plans in `specs/039-add-workout-streaks-weekly-goals/quickstart.md`. Earlier home-page measurements are historical and do not verify the new route.
- [ ] T035 Run frontend build/Vitest with `npm --prefix src/WorkoutTracker.Web`, focused `src/WorkoutTracker.UnitTests/WorkoutTracker.UnitTests.csproj` and `src/WorkoutTracker.E2ETests/WorkoutTracker.E2ETests.csproj` checks, and full E2E where supported; record results, the missing existing lint script, and blockers in `specs/039-add-workout-streaks-weekly-goals/quickstart.md`. The full browser run predates the page move.
- [X] T036 Move weekly goal and streak from home to `/weekly-goal`, add the final sidebar link with a target icon, and test desktop/mobile navigation, active state, direct entry, reload, and page re-entry.
- [X] T037 Show the longest historical completed-week streak, preserve exact bounded continuations across missed weeks and gaps, and place the full-width blue “Edit weekly goal” button below and outside the summary block. Hide it while loading, pending, or editing and restore it when the summary is ready and the editor is closed.

## Dependencies & Execution Order

`Setup → Foundational → US1 → US2 → US3 → Polish`

- T003 follows T002; T004 follows T003; T005 can run alongside T002. T006 precedes revision implementation T007.
- The unit, API, and browser tests within each story can run concurrently in their separate files after the preceding phase. T011 precedes T012/T013; the complete GET contract in T012 requires T013's bounded engine before the US1 checkpoint. T014 and T015 are independently parallel after the contract is established; T016 integrates them.
- US2 displays and tests the exact streak already required by the API contract; US3 verifies freshness and concurrency. The stories share calculator, API, and weekly goal page files and are intentionally sequenced to avoid conflicting edits.
- T031 and T032 can run in parallel after implementation stabilizes. T033–T035 update the same quickstart evidence and should be coordinated sequentially.

## Parallel Examples

- US1: T008, T009, and T010 target distinct unit, API, and browser test files.
- US2: T018, T019, and T020 target those three distinct test files after US1.
- US3: T024, T025, and T026 target those three distinct test files after US2; T027 follows T025 because both edit the API test file.

## Incremental Delivery

1. Complete setup and revision-fenced persistence.
2. Deliver US1 with valid goal editing, exact current progress, and a truthful complete/pending API contract.
3. Add the separate streak presentation in US2.
4. Validate and harden freshness under real mutations and continuation races in US3.
5. Complete security, usability, performance, documentation, and regression gates before release.
