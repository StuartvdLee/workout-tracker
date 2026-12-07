# Feature Specification: Celebrate Exercise Personal Records

**Feature Branch**: `stuartvdlee-celebrate-exercise-records`

**Created**: 2026-11-30

**Status**: Draft

**Input**: User description: "Celebrate exercise personal records with confetti" (Issue #194)

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Recognize a new exercise record (Priority: P1)

After saving a workout, the user can see which exercise results establish a new highest recorded weight for that exercise and which specific weight entry set the record.

**Why this priority**: Identifying and celebrating progress is the core value of this feature.

**Independent Test**: Save workouts with known exercise weights and verify that the completion experience identifies only weights that exceed the prior best for the same exercise.

**Acceptance Scenarios**:

1. **Given** an exercise has no earlier valid or malformed recorded weight, **When** the user saves its first valid weighted result, **Then** that result is identified as the exercise's first personal record.
2. **Given** a prior completed session has a recorded weight for an exercise, **When** a new completed workout has a higher weight for that exercise, **Then** the new highest weight is identified as a personal record beside the corresponding weight result.
3. **Given** an exercise's current highest weight equals its previous best, **When** the workout is saved, **Then** the tied result is not identified as a new personal record.
4. **Given** a workout contains more than one exercise that exceeds its prior best, **When** the workout is saved, **Then** each qualifying exercise result is identified independently.

---

### User Story 2 - Celebrate records when reviewing workout history (Priority: P2)

When the user opens a completed-workout page that contains one or more current exercise personal records, the page celebrates those records. The celebration is replayed on each visit and does not rely on motion when the user has requested reduced motion.

**Why this priority**: Repeated visits should recognize records consistently while respecting user motion preferences.

**Independent Test**: Open a completed-workout page containing a record, revisit it, then repeat with reduced motion enabled; verify the celebration behavior each time.

**Acceptance Scenarios**:

1. **Given** a completed-workout page contains at least one exercise personal record, **When** the user opens the page, **Then** a brief confetti celebration plays.
2. **Given** the user has opened that same record page before, **When** they open it again, **Then** the celebration plays again.
3. **Given** the user has enabled reduced motion, **When** they open a page containing an exercise personal record, **Then** the record remains clearly identified and no confetti animation plays.
4. **Given** a completed-workout page contains no exercise personal record, including a page whose only record is a workout-total record, **When** the user opens the page, **Then** no confetti celebration plays.

---

### User Story 3 - Keep records accurate as history changes (Priority: P2)

When a user edits or deletes a historical workout, personal records shown in workout history continue to reflect the remaining completed sessions and their recorded weights.

**Why this priority**: Historical changes must not leave record indicators or celebrations attached to results that are no longer records.

**Independent Test**: Create multiple dated sessions for an exercise, edit or delete a session that affects the highest weight, and verify record indicators against the resulting history.

**Acceptance Scenarios**:

1. **Given** a historical session's recorded weight is edited, **When** the user reviews affected workout pages, **Then** personal records reflect the edited history and no longer identify an obsolete record.
2. **Given** a session holding an exercise's highest recorded weight is deleted, **When** the user reviews the remaining workout history, **Then** the highest remaining qualifying result is identified and deleted results are not treated as records.
3. **Given** a historical edit or deletion does not change an exercise's highest recorded weight, **When** the user reviews its workout pages, **Then** the valid personal record remains identified.
4. **Given** an affected exercise history is being recalculated, **When** the user opens one of its workout pages, **Then** that exercise's record status is unavailable until recalculation completes, and no unsupported badge or celebration is shown.

### Edge Cases

- An exercise has no earlier valid or malformed nonempty weight; its first valid recorded weight is its initial personal record.
- A result with a missing weight is ignored for comparison and is never treated as zero. A malformed nonempty weight makes that session and later comparisons unavailable until the malformed history is corrected or removed.
- A result ties the prior highest weight; it is not a new record.
- Multiple exercises in one workout independently establish records.
- Multiple entries for the same exercise in a workout are evaluated using that workout's highest recorded weight for that exercise; equal highest entries in the same workout may each be marked, but count as one record event.
- Editing or deleting historical results changes the record comparison for the remaining history.
- Reduced-motion preferences suppress confetti, but not textual or badge-based record identification.
- Pages with no records do not trigger a celebration.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: After a workout is saved, the completion experience MUST clearly identify each exercise whose highest recorded weight in that workout exceeds the highest recorded weight in prior completed sessions.
- **FR-002**: The first valid recorded weight for an exercise MUST be identified as its initial personal record when no earlier malformed nonempty weight makes the comparison unavailable.
- **FR-003**: A trophy emoji with an accessible "Personal record" label MUST appear beside the specific weight result that establishes the record.
- **FR-004**: A result MUST NOT be identified as a new record when its weight ties or is below the prior highest recorded weight for that exercise.
- **FR-005**: The system MUST evaluate multiple exercises independently and MUST NOT compare weights across different exercises.
- **FR-006**: Missing weights MUST be excluded from comparisons and MUST NOT be treated as zero. A malformed nonempty current or earlier weight MUST make the affected comparison unavailable until corrected or removed; it MUST NOT establish a record.
- **FR-007**: When a completed-workout page contains one or more exercise personal records, the system MUST play a brief confetti celebration each time the page is opened. A workout-total record alone MUST NOT trigger this feature's celebration.
- **FR-008**: The system MUST NOT play confetti on pages without personal records.
- **FR-009**: The system MUST respect the user's reduced-motion preference by suppressing confetti animation while preserving clear record identification.
- **FR-010**: Record identification MUST reflect the current completed workout history after a historical workout or weight is edited or deleted. While an affected exercise history is being reclassified, its record status MUST be unavailable and MUST NOT produce a badge or celebration.
- **FR-011**: The system MUST reconcile existing workout history, including entries whose weights are unavailable, through an idempotent rollout process; record statuses MUST remain unavailable until the relevant reconciliation completes.
- **FR-012**: Focused automated tests MUST cover record detection, first-time entries, ties, missing weights, multiple records, historical edits and deletions, repeated page visits, and reduced-motion behavior.
- **FR-013**: Historical reclassification MUST run in durable batches of no more than 250 exercise-session projections per database transaction; session mutations MUST enqueue affected exercises without scanning their full histories synchronously.

### Key Entities *(include if feature involves data)*

- **Completed Workout Session**: A dated, saved workout containing exercise results and any recorded weights; sessions provide the history used for comparisons.
- **Exercise Result**: A recorded weight for an exercise in a completed session, including whether the weight is available.
- **Exercise Personal Record**: The highest valid recorded weight for one exercise in a completed session that exceeds the highest valid weight in earlier completed sessions; the first valid result is the initial record, and ties do not create a new record.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In all tested histories, the first valid weight is an initial record when no earlier valid or malformed nonempty weight exists; each later identified record matches the highest valid weight for that exercise and strictly exceeds the prior best. Ties and unavailable comparisons produce no new record.
- **SC-002**: In all tested edit and deletion cases, record indicators match the remaining completed workout history.
- **SC-003**: In 100% of page-opening checks, a page with records triggers confetti on every visit unless reduced motion is enabled; pages without records never trigger it.
- **SC-004**: In at least 95% of supported-device checks, record identification and any permitted celebration are visible within 1 second after the workout page content becomes available.
- **SC-005**: Users can identify a personal record without relying on animation, color, or motion.
- **SC-006**: Each reclassification transaction processes no more than 250 exercise-session projections, and every affected status remains unavailable until its exercise history has been fully reconciled.

## Assumptions

- A record is evaluated chronologically: a workout's exercise result is compared with completed sessions for that same exercise that occurred earlier.
- A workout's candidate record weight is the highest available weight recorded for that exercise in that workout.
- A first valid weight for an exercise is an initial record only if no earlier malformed nonempty weight prevents comparison; a later equal weight is a tie, not a new record.
- Missing weights are excluded from record comparisons rather than inferred; malformed nonempty weights make the affected comparison unavailable until corrected or removed.
- The record page is the existing completed-workout page that presents the workout's exercise results.
- Historical records are derived from the current available workout history; editing or deleting history may change which remaining session contains a record.
- Confetti is brief decorative feedback; personal-record information remains understandable without it.
- Existing workout access and history-retention behavior remain unchanged.
- Reclassification is asynchronous and durable so edit/delete transactions do not perform history-sized work; affected records may temporarily display as unavailable while queued work completes.
- The completion page's confetti trigger is specifically an exercise PR; existing workout-total record semantics remain outside this feature.
