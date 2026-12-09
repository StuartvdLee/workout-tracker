---
description: "Task list for exercise personal records and confetti"
---

# Tasks: Celebrate Exercise Personal Records

**Input**: Design documents from `/specs/038-exercise-personal-records/`

**Prerequisites**: `plan.md`, `spec.md`, `research.md`, `data-model.md`, `contracts/`, and `quickstart.md`

**Tests**: Focused automated tests are required by FR-012 and the project constitution; add regression tests before the corresponding implementation tasks.

**Organization**: Tasks are grouped by user story and ordered by priority. The existing app, API, database models, and test projects already provide the shared foundation.

**Task format**: `- [ ] T### [P?] [US#] Description including file path`

## Phase 1: Setup

**Purpose**: Project initialization and shared infrastructure.

No setup tasks are required. The existing .NET/TypeScript projects, session-detail route, record projections, and test fixtures support this feature.

---

## Phase 2: Foundational

**Purpose**: Blocking prerequisites shared by all user stories.

No foundational changes are required; implementation can proceed directly within the existing record and session-detail paths.

---

## Phase 3: User Story 1 - Recognize a New Exercise Record (Priority: P1) — MVP

**Goal**: Show an accessible PR badge beside only the logged weight that establishes a first or improved record, while keeping ties and unavailable values unmarked.

**Independent Test**: Create completed sessions with first, improved, tied, missing, duplicate-exercise, and multiple-exercise weights; open their detail pages and verify badges appear only beside qualifying weights.

### Tests for User Story 1

- [X] T001 [US1] Add Playwright coverage for duplicate and mixed exercise-record states, and API coverage for first, improved, tied, unavailable, and multiple-exercise rows; verify only equal maximum rows are badge-eligible in `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs` and `src/WorkoutTracker.UnitTests/Api/SessionApiTests.cs`.

### Implementation for User Story 1

- [X] T002 [US1] Add the row-specific `isRecordWeight` response value by comparing parsed `LoggedExercise.LoggedWeight` with `ExerciseRecordProjection.RecordWeight` only when `ExerciseRecordProjection.RecordStatus` is `record`; update response integration tests in `src/WorkoutTracker.Api/Program.cs` and `src/WorkoutTracker.UnitTests/Api/SessionApiTests.cs` (canonical constraints: `specs/038-exercise-personal-records/data-model.md`, `LoggedExercise.LoggedWeight`, `ExerciseRecordProjection.RecordWeight`, `ExerciseRecordProjection.RecordStatus`).
- [X] T003 [US1] Add the `isRecordWeight` response type and render an accessible trophy in `.session-detail__exercise-record` only on eligible rows in `src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts`.
- [X] T004 [P] [US1] Style `.session-detail__exercise-record` with existing theme tokens, readable contrast, and no color-only signaling in `src/WorkoutTracker.Web/wwwroot/css/styles.css`.

**Checkpoint**: A completed-workout detail page independently identifies each qualifying exercise PR and the exact row(s) that hold it.

---

## Phase 4: User Story 2 - Celebrate Records on Revisit (Priority: P2)

**Goal**: Play a brief confetti celebration every time a page with a current exercise PR is opened, without motion for users who request reduced motion. Workout-total records alone do not trigger this feature.

**Independent Test**: Open and reload a PR page, a non-record page, a pending/unavailable page, and a PR page under reduced motion; confirm repeat celebration only in the permitted case and a persistent accessible trophy.

### Tests for User Story 2

- [X] T005 [US2] Add Playwright coverage for first and repeat visits, no-exercise-record and pending pages, workout-total-only records, reduced-motion preference, and decorative overlay behavior in `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs`.

### Implementation for User Story 2

- [X] T006 [US2] Trigger a bounded confetti overlay only when a current exercise record is present, skip it when reclassification is pending or reduced motion is enabled, and add non-interactive CSS animation and cleanup in `src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts` and `src/WorkoutTracker.Web/wwwroot/css/styles.css`.

**Checkpoint**: Every qualifying page visit celebrates; reduced-motion and pending-history states retain clear and accurate status without confetti.

---

## Phase 5: User Story 3 - Keep Records Accurate as History Changes (Priority: P2)

**Goal**: Reclassify exercise PRs in chronological order after historical edits or deletions using durable bounded work, including histories created before rollout.

**Independent Test**: Edit or delete an earlier maximum and verify affected sessions remain unavailable until the worker finishes, then report classifications matching current history; verify unrelated exercises remain unchanged.

### Tests for User Story 3

- [X] T007 [P] [US3] Add focused unit tests for chronological classification, first valid weight, ties, and missing/malformed weights in `src/WorkoutTracker.UnitTests/Api/WorkoutRecordCalculatorTests.cs`; verify cursor/generation invalidation and the 250-projection boundary in `SessionApiTests.cs`.
- [X] T008 [P] [US3] Add API tests for edit/delete enqueueing, pending-status suppression, cross-workout reclassification, malformed-weight correction, stale histories after completed legacy backfill, and persisted worker cursor/retry behavior in `src/WorkoutTracker.UnitTests/Api/SessionApiTests.cs` (canonical constraints: `specs/038-exercise-personal-records/data-model.md`, `LoggedExercise.LoggedWeight`, `ExerciseRecordProjection.CurrentMaximumWeight`, `ExerciseRecordProjection.RecordWeight`, `ExerciseRecordProjection.RecordStatus`).

### Implementation for User Story 3

- [X] T009 [US3] Implement durable per-exercise reclassification jobs and singleton rollout reconciliation state; process chronological batches of at most 250 `ExerciseRecordProjection` rows per transaction and persist cursor/generation state for safe retry (canonical fields: `specs/038-exercise-personal-records/data-model.md`, `ExerciseRecordProjection.CurrentMaximumWeight`, `ExerciseRecordProjection.RecordWeight`, `ExerciseRecordProjection.RecordStatus`) in `src/WorkoutTracker.Api/WorkoutRecordFactManager.cs`, `src/WorkoutTracker.Api/WorkoutRecordFactBackfiller.cs`, and the required infrastructure models/migration.
- [X] T010 [US3] Enqueue affected exercise IDs in existing edit/delete transactions, invalidate stale job generations, and have session-detail reads report affected `ExerciseRecordProjection.RecordStatus` as unavailable while initial or per-exercise reconciliation is pending; do not scan history in mutation requests (canonical fields: `specs/038-exercise-personal-records/data-model.md`, `LoggedExercise.LoggedWeight`, `ExerciseRecordProjection.CurrentMaximumWeight`, `ExerciseRecordProjection.RecordWeight`, `ExerciseRecordProjection.RecordStatus`) in `src/WorkoutTracker.Api/Program.cs`.

**Checkpoint**: Edits, deletions, and rollout reconcile existing exercise histories without unbounded request transactions or exposing partial classifications.

---

## Phase 6: Polish & Cross-Cutting Validation

**Purpose**: Validate security, experience consistency, performance, and regression behavior across the feature.

- [X] T011 Add an E2E security regression verifying exercise names remain text-only when containing markup-like text and PR labels stay accessible in `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs`.
- [X] T012 Measure 100 session-detail visits against a 1,000-session history; verify 95%-within-1-second UI availability, one detail request per visit, mutation query work independent of history size, at most 250 projections per worker transaction, and no records exposed while pending; record results in `specs/038-exercise-personal-records/quickstart.md`.
- [X] T013 Run the frontend build/Vitest and focused unit/API and E2E regression commands from `specs/038-exercise-personal-records/quickstart.md`, then record results in that file.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: No work; existing projects and dependencies are in place.
- **Foundational (Phase 2)**: No work; the current API, projections, and test harness are sufficient.
- **User Stories (Phase 3+)**: Begin directly. US1 and US3 can proceed independently; US2 uses the detail-page files from US1.
- **Polish (Phase 6)**: Depends on US1–US3 implementation.

### User Story Dependencies

- **US1 (P1)**: Independent; delivers the MVP PR badge using the existing session-detail API plus an additive row-level value.
- **US2 (P2)**: Depends on US1's response and page integration (T002–T004); shares the detail page and stylesheet.
- **US3 (P2)**: Independent from UI work; T007/T008 tests precede T009/T010 implementation.

### Within Each User Story

- Add focused regression tests before the corresponding implementation tasks.
- T002 follows T001; T003 follows T002; T004 may run in parallel with T002/T003 after T001 because it changes a separate stylesheet.
- T005 follows T003/T004; T006 follows T005.
- T007 and T008 may run in parallel; T009 follows both; T010 follows T009.
- T011–T013 run after implementation; performance evidence and final regression results are recorded in `quickstart.md`.

### Parallel Opportunities

- **T004 with T002/T003**: Badge styling is isolated to `styles.css`.
- **T007 + T008**: Unit and API tests are independent before reclassifier implementation.
- **US1 and US3**: UI and chronological API work are independent until integrated.
- **US2 follows US1**: Confetti integration shares the same TypeScript/CSS files as the badge.

## Implementation Strategy

### MVP First (User Story 1)

1. Add and fail the PR badge and mixed-weight duplicate-row E2E tests (T001).
2. Add the precise API row indicator and accessible badge rendering/styles (T002–T004).
3. Validate US1 independently and deliver the readable PR indicator.

### Incremental Delivery

1. Complete US1 for a visible, accessible exercise PR badge on only the record-holding row(s).
2. Add US2 repeat-visit confetti and reduced-motion behavior.
3. Add US3 durable bounded reconciliation after edits/deletes and for existing histories.
4. Complete cross-cutting security, performance, and regression checks.

## Notes

- `[P]` marks work that can proceed in parallel on separate files without waiting on incomplete dependencies.
- `[US#]` links each story task to its user scenario in `spec.md`.
- Feature 037 workout-total record behavior remains unchanged; a workout-total record alone does not trigger confetti.
- Tests are required by the feature specification and repository constitution.
