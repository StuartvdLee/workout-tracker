# Feature Specification: Add Workout Streaks and Weekly Goals

**Feature Branch**: `stuartvdlee-workout-streaks-weekly-goals`

**Created**: 2026-12-09

**Status**: Draft

**Input**: User description: "Issue #195: Add a configurable weekly workout goal and a streak shown on the home page. Users can set a positive workouts-per-week goal, see completed workouts against the target, and see consecutive weeks in which the goal was met. Count completed sessions by a defined local week boundary, handle multiple workouts on the same day and empty weeks, keep results accurate after edits or deletions, and define the effect of goal changes on streaks."

**Subsequent direction**: Move the weekly goal and streak to a separate page, linked as the last sidebar item with a fitting icon.

**Further direction**: Show the longest completed-week streak as well as the current streak. Place the full-width blue edit button outside and below the streak block.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Set and track a weekly goal (Priority: P1)

As a person building a consistent training habit, I want to choose a weekly workout target and see my completed workouts against it on the weekly goal page so that I can tell how close I am to my goal.

**Why this priority**: A configurable goal and visible progress are the core value of this feature and work independently of streak history.

**Independent Test**: Set a positive whole-number goal, complete workouts, and verify that the weekly goal page shows the current week's count, target, and corresponding progress indicator.

**Acceptance Scenarios**:

1. **Given** a user has no saved goal, **When** they view the weekly goal page, **Then** they see the initial weekly goal and current-week progress.
2. **Given** a user enters a positive whole-number goal, **When** they save it, **Then** the new target is displayed with the current week's completed-session count and progress.
3. **Given** two completed sessions occurred on the same local calendar day, **When** the user views weekly progress, **Then** both sessions count toward the goal.
4. **Given** a user enters a value outside 1–2,147,483,647 or a non-whole number, **When** they try to save the goal, **Then** the value is rejected and the previously valid goal remains in effect.
5. **Given** the user opens the sidebar, **When** they select its last item, “Weekly goal”, **Then** the dedicated page opens and the sidebar identifies it as active; direct entry and reload also open that page.
6. **Given** the weekly summary is ready, **When** the user views the page, **Then** the full-width blue “Edit weekly goal” button appears below and outside the summary block; selecting it opens the goal editor.

---

### User Story 2 - Understand completed-week consistency (Priority: P2)

As a person tracking consistency over time, I want to see my current and longest runs of completed weeks that met my goal, separately from this week's in-progress total, so that I can understand my established streak without treating an unfinished week as a failure.

**Why this priority**: The streak adds motivation and historical context after the user can see and understand the current week's goal.

**Independent Test**: Supply completed-session histories spanning qualifying weeks, a missed week, and the current week; verify current progress and both completed-week streaks are shown separately.

**Acceptance Scenarios**:

1. **Given** the two most recently completed local weeks met their applicable goals and the week before them did not, **When** the user views the weekly goal page, **Then** the completed-week streak is two.
2. **Given** the current local week has not ended and its goal is not yet met, **When** the user views the weekly goal page, **Then** the prior completed-week streak remains unchanged and current-week progress is shown separately.
3. **Given** a completed local week had no completed sessions, **When** the user views the streak after that week ends, **Then** that week breaks the streak.
4. **Given** a week boundary occurs at local Monday 00:00, **When** a completed session falls before or at/after that boundary, **Then** it is assigned to the correct respective local calendar week.
5. **Given** an older qualifying run is longer than the current streak, **When** the user views the weekly goal page, **Then** the longest streak shows that older run, even if missed or empty weeks separate it from the current streak.
6. **Given** the current week has met its goal but has not ended, **When** the user views the streaks, **Then** neither streak includes the current week.

---

### User Story 3 - Keep progress accurate as history changes (Priority: P3)

As a person maintaining workout history, I want progress and streaks to reflect edits, deletions, and goal changes so that the weekly goal page continues to match my actual records and the goal I chose.

**Why this priority**: Derived progress is only trustworthy when changes to its source records and target have predictable effects.

**Independent Test**: Edit an existing completed workout, delete a workout, and change the goal; verify progress and streak match the saved history and the stated goal rules.

**Acceptance Scenarios**:

1. **Given** a completed session's available exercise or effort details are edited, **When** the user views the weekly goal page, **Then** that session remains counted once in its original completion week and the streak reflects current saved history.
2. **Given** a completed session is deleted, **When** the user views the weekly goal page, **Then** the affected week's count and any resulting streak are updated.
3. **Given** a user changes the weekly goal during the current week, **When** the user views progress, **Then** the current week's count is compared with the new goal and past completed weeks retain the goal that applied to each of them.
4. **Given** a user has no completed workout history, **When** they view the weekly goal page, **Then** progress is zero against the goal and the completed-week streak is zero.
5. **Given** a week has ended in one time zone, **When** the user moves to another time zone across a Monday boundary and changes the goal, **Then** revisiting the first time zone does not change the goal that applied to that completed week.

### Edge Cases

- A week with sessions fewer than the goal breaks the consecutive completed-week streak once that local week has ended.
- A current week that has not met its goal does not break the streak before the week ends.
- A week with more completed sessions than the goal shows progress as achieved without counting extra sessions as additional weeks.
- Multiple completed sessions on one day count separately; duplicate display dates do not collapse distinct sessions.
- Editing a completed session's currently supported details does not change its completion date or whether it counts.
- A user's week is based on the local calendar dates used by the existing workout history; a week starts Monday at 00:00 and ends at the next Monday at 00:00.
- If all sessions are deleted, the history is treated as empty and the streak is zero.
- The longest streak is zero for empty history and may remain nonzero when the current streak is zero.
- Invalid goal input is rejected without replacing the last valid goal.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The system MUST provide each user with an initial weekly workout goal of three completed sessions.
- **FR-002**: Users MUST be able to change their weekly goal to any whole number from 1 through 2,147,483,647 inclusive.
- **FR-003**: The weekly goal page MUST show the current local week's completed-session count, the active weekly goal, and a progress indicator comparing the two.
- **FR-004**: The system MUST count each completed workout session once, including multiple distinct sessions completed on the same local calendar day; active or otherwise incomplete sessions MUST NOT count.
- **FR-005**: The system MUST assign sessions to local calendar weeks using the date and time shown for that session in existing workout history. A week MUST begin Monday at 00:00 local time and end at the following Monday at 00:00 local time.
- **FR-006**: The weekly goal page MUST show the number of consecutive fully completed local weeks that met the goal applicable to each week, separately from the current week's progress.
- **FR-007**: An unfinished current week MUST NOT break the completed-week streak. Once a week is complete, it MUST count toward the streak if its completed-session count met its applicable goal; otherwise it MUST break the streak. A completed week with no sessions MUST break the streak.
- **FR-008**: A goal change MUST apply to the entire current local week. Each completed week is evaluated using the last goal saved strictly before its ending instant, or the default if none was saved. Later goal changes MUST NOT alter the goal applicable to that same time-zone-specific completed week, including when the browser time zone changes.
- **FR-009**: Creating or deleting a completed session MUST be reflected in affected progress and streak calculations. Editing the session details supported by existing history MUST leave its completion week and its single-session count unchanged.
- **FR-010**: With no completed sessions, the system MUST show zero current-week progress and a zero completed-week streak while retaining the user's active goal.
- **FR-011**: The goal and progress MUST use only the workout history stored for the existing single-user application dataset. This feature MUST NOT introduce shared goals, cross-installation data access, or a new identity model.
- **FR-012**: The weekly goal page MUST make the current week's status distinguishable from the completed-week streak, including when the current week's goal has already been met.
- **FR-013**: The sidebar MUST link to `/weekly-goal` as its last item, labelled “Weekly goal” and accompanied by a target icon. The page MUST support direct navigation and reload, and the home page MUST no longer display the goal.
- **FR-014**: The weekly goal page MUST show the longest consecutive run of qualifying completed weeks across all available history, separately from the current streak. The unfinished current week MUST NOT contribute.
- **FR-015**: The weekly goal edit button MUST appear below and outside the streak block, match the full-width blue “Edit session” button and retain an accessible name.
- **FR-016**: A server execution-strategy retry within the same goal PUT after an ambiguous commit MUST NOT append a duplicate goal event, assign a new revision or timestamp, or overwrite a later save; separate client PUT requests are not deduplicated.
- **FR-017**: Before enforcing active-continuation capacity on an initial GET, the system MUST remove expired or revision-invalid states using bounded cleanup of no more than 20 states per request, prioritizing nonexpired revision-invalid states.

### Quality Requirements

- **Security**: Goal changes and workout-derived progress MUST remain within the existing single-user dataset and access scope; this feature MUST NOT claim or introduce user-account isolation.
- **User experience**: The goal, current-week progress, and completed-week streak MUST have distinct, understandable labels; invalid goal values MUST receive clear feedback without silently changing the saved target.
- **Performance**: For a representative history spanning up to five years with up to 1,000 completed sessions and 260 goal changes, the weekly goal page MUST display the goal, current progress, and streak in under one second after the page becomes available. Every one of 100 measured loads MUST meet this limit.
- **Testing**: Automated tests MUST cover local week boundaries, multiple sessions on one day, empty weeks and empty history, goal changes, and session edits and deletions.

### Key Entities

- **Weekly workout goal**: A user's positive whole-number target for completed sessions in a local calendar week, with the goal applicable to each completed week.
- **Completed workout session**: A workout record with a completion date and time that qualifies toward the user's weekly count.
- **Local calendar week**: A Monday-to-Monday period used to group completed sessions and determine whether the applicable weekly goal was met.
- **Completed-week streak**: The number of consecutive fully elapsed local weeks that met their applicable weekly goals, distinct from the current week's progress.
- **Longest completed-week streak**: The longest consecutive run of fully elapsed qualifying local weeks across the available history, including runs before a missed week.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: In all defined acceptance and boundary test histories, the displayed weekly count equals the number of qualifying completed sessions assigned to that local week.
- **SC-002**: In all defined streak test histories, the displayed completed-week streak equals the number of consecutive fully elapsed weeks meeting their applicable goals, and an unfinished current week never changes that count.
- **SC-003**: At least 90% of users in a usability test can identify the current week's progress, goal, and completed-week streak within five seconds of viewing the weekly goal page.
- **SC-004**: In all 100 representative loads with a history spanning up to five years, at most 1,000 completed sessions, and at most 260 goal changes, the weekly goal page displays the goal, progress, and streak in under one second after becoming available.
- **SC-005**: In all defined longest-streak test histories, the displayed longest streak equals the maximum qualifying run across completed weeks, including older runs separated by missed or empty weeks.

## Assumptions

- The initial weekly goal is three completed workout sessions; the user can change it at any time.
- The goal control is available on the dedicated weekly goal page reached from the sidebar.
- “Completed workout” means a persisted session in workout history; active browser drafts are excluded.
- The app's existing local workout-history date is the reference for local week assignment. Week boundaries are Monday 00:00 through the following Monday 00:00 in that local time.
- The current week's goal is the most recently saved goal at the time of viewing; a change takes effect for the entire current week. Each completed week uses the last goal saved strictly before its ending instant.
- Weeks without a goal change inherit the most recently saved goal before their ending instant; before the first saved change, the applicable goal is three.
- Local week assignment uses the browser's current time zone, consistent with the existing statistics period controls.
- Changing the browser time zone can regroup sessions and change the set of displayed local weeks. A completed week is identified by its time zone and local Monday; its goal is fixed by that week's ending instant, even after switching away and back.
- Existing history editing changes exercise or effort details, not a session's completion status or completion time. Adding those editing capabilities is outside this feature.
- Histories larger than the representative performance workload remain supported without truncating the streak; the interface may show an explicit calculation-in-progress state while the exact result is calculated.
- The completed-week streak counts fully elapsed weeks only. The current week's progress and whether its goal is met are shown separately, and the current week joins or breaks the streak only after it has ended.
- Progress above the target is treated as goal achieved; extra sessions count toward the weekly total but do not add to the streak.
- The feature uses the existing single-user workout-history model and does not add accounts, social, shared-goal, or cross-user progress. Existing deployment access controls remain unchanged and are not asserted to provide user-level isolation.
