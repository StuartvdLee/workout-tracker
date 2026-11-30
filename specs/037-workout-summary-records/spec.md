# Feature Specification: Post-Workout Summary and Personal Records

**Feature Branch**: `037-celebratory-workout-summary`

**Created**: 2026-11-30

**Status**: Implemented; performance and startup verification outstanding

**Input**: User description: "Show a celebratory post-workout summary and personal records." (Issue #196)

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Review completed workout results (Priority: P1)

After saving a completed workout, the user sees a celebratory summary of that workout, including its name and date, available session and exercise results, and totals for completed exercises, sets, reps, and weight moved.

**Why this priority**: This is the primary outcome of the feature and gives users immediate, meaningful feedback when they finish a workout.

**Independent Test**: Complete and save a workout with known exercise, set, and weight data; verify the summary appears and its displayed results and totals match the completed workout.

**Acceptance Scenarios**:

1. **Given** a completed workout with recorded exercise and set results, **When** the user saves it, **Then** a celebratory summary shows the workout name, date, available results, exercise count, completed-set count, total reps, and total weight moved.
2. **Given** each completed set represents 10 reps and has a recorded weight, **When** the summary totals are calculated, **Then** total reps equal completed sets multiplied by 10 and total weight moved equals the sum of each completed set's weight multiplied by 10.
3. **Given** a workout contains missing or legacy weight values, **When** its summary is shown, **Then** unavailable weights are not fabricated or treated as zero, and any partial or unavailable total is clearly identified.

---

### User Story 2 - Celebrate personal records (Priority: P2)

The system identifies when the completed workout sets a new highest recorded weight for an exercise, and the summary shows a new total-weight record only for that specific workout.

**Why this priority**: Personal records make progress visible while keeping comparisons meaningful across exercises and workout types.

**Independent Test**: Compare sessions containing known exercise weights and workout totals; verify records are awarded only against the correct prior exercise or the same workout, and missing data does not create a record.

**Acceptance Scenarios**:

1. **Given** an exercise has a higher recorded weight in a different workout than before, **When** the user saves the current workout, **Then** that higher weight is recognized as a personal record for the exercise.
2. **Given** a completed workout's total weight moved exceeds prior sessions of that same workout, **When** the summary is shown, **Then** it identifies a new total-weight record for that workout.
3. **Given** another workout has a larger total weight moved, **When** the current workout's record is evaluated, **Then** the other workout's total is not used as a comparison.
4. **Given** there is no prior comparable record or the current total is incomplete due to missing weights, **When** records are evaluated, **Then** the summary does not claim an unsupported total-weight record.

---

### User Story 3 - Read the summary on any device (Priority: P2)

The user can review the summary and recognize workout-total record messages on a narrow mobile screen or with assistive technology.

**Why this priority**: Workout completion should remain understandable and usable regardless of screen size or how the user accesses the interface.

**Independent Test**: Review the summary at a narrow mobile viewport and with keyboard and screen-reader access; verify the results remain readable and any displayed workout-total record is communicated without relying on color.

**Acceptance Scenarios**:

1. **Given** the user opens a completed-workout summary on a narrow mobile screen, **When** they review its contents, **Then** the summary remains usable without requiring horizontal scrolling to understand its key results.
2. **Given** the summary contains a workout-total record highlight, **When** it is read without color perception or through assistive technology, **Then** the record is still clearly identified in text and accessible information.
3. **Given** the workout sets a new total-weight record, **When** the summary is displayed, **Then** the total-weight metric card and its text are highlighted in gold in both light and dark themes, while the record remains explicitly identified in text.

### Edge Cases

- Some or all completed sets have missing or legacy weight values; do not infer missing values, and distinguish a partial total from a fully calculated total.
- The workout name, date, or some exercise results are unavailable; show available information without inventing missing details.
- There are no prior exercise or same-workout records; do not imply a comparison was made, and identify a first recorded result as a record only when it can be determined from the available history.
- The same exercise appears more than once in a completed workout; evaluate its highest recorded weight for the current workout against prior workouts.
- A workout's total cannot be compared because one or more completed sets have no recorded weight; do not announce a total-weight record for that session.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: After a completed workout is saved, the system MUST immediately show a celebratory summary for that saved workout.
- **FR-002**: The summary MUST show the completed workout's name and date, along with available session and exercise results.
- **FR-003**: The summary MUST show the number of exercises with completed work, completed sets, total reps, and total weight moved.
- **FR-004**: The system MUST calculate total reps as 10 per completed set.
- **FR-005**: The system MUST calculate total weight moved by summing the recorded weight multiplied by 10 for each completed set.
- **FR-006**: Missing or legacy weight values MUST NOT be invented or silently treated as zero. A total that excludes unavailable weights MUST be identified as partial; when no weight values are available, the total MUST be identified as unavailable.
- **FR-007**: The system MUST identify a new exercise personal record when the exercise's highest recorded weight in the current workout exceeds its highest recorded weight in prior workouts. Comparisons MUST be for the same exercise, regardless of workout identity.
- **FR-008**: The system MUST compare a workout's total weight moved only with prior sessions of that same workout, and MUST NOT compare totals across different workouts.
- **FR-009**: The system MUST NOT identify a total-weight personal record when the current workout total is incomplete or cannot be compared reliably.
- **FR-010**: The summary MUST adapt its metric columns to the summary card's width, keep words intact when labels wrap, remain usable on mobile-sized screens, and communicate workout-total records in text as well as with a gold-highlighted total-weight metric in light and dark themes.
- **FR-011**: Focused automated tests MUST cover summary contents and calculations, missing or legacy data, and exercise and workout personal-record comparisons, including comparisons across different workouts.

### Key Entities *(include if feature involves data)*

- **Completed Workout Session**: A saved occurrence of a workout, including its workout identity, date, completed exercises, sets, and available recorded weights.
- **Exercise Personal Record**: The highest recorded weight for one exercise across completed workout sessions, independent of which workout contains the exercise.
- **Workout Total-Weight Record**: The highest comparable total weight moved across completed sessions of one specific workout; totals from different workouts are not comparable.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In at least 95% of completed-workout trials, the summary is visible within 2 seconds of saving.
- **SC-002**: In all verification cases with complete recorded weights, displayed exercise and set counts, reps, and total weight moved exactly match the completed workout data and specified calculations.
- **SC-003**: In all verification cases, exercise record states are correctly calculated and workout-total records are correctly displayed, including when the same exercise appears in different workouts, different workouts have different total weights, or comparison data is missing.
- **SC-004**: Users can review the summary at a 320-pixel-wide mobile viewport without horizontal scrolling to understand its key results, and displayed workout-total record messages remain understandable without color.

## Assumptions

- Each completed set represents exactly 10 reps, as specified by the feature request.
- Each saved exercise entry represents an exercise performed in the session; the session's selected set count applies to every saved exercise, and its recorded weight is the weight used for each set.
- Exercise count means the number of distinct exercises with at least one completed set in the saved session. Completed-set count is the selected set count multiplied by the number of saved exercises.
- If a legacy session has no set count, retain its available exercise results but identify set count, reps, and total weight moved as unavailable rather than inferring them.
- When some set weights are unavailable, known weights may contribute to a clearly labeled partial total, but that partial total cannot qualify as a workout total-weight personal record.
- A record requires a strictly higher recorded weight or total than the comparable prior record; a tie does not create a new record.
- Personal-record messages on a saved historical workout reflect the history known when that workout was completed. Later edits or deletions do not rewrite older record messages, but affect record comparisons for future completions.
- The feature uses the workout and session history already available to the user and does not change who may access that history.
