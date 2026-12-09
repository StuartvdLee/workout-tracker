# Research: Celebrate Exercise Personal Records

**Feature**: `038-exercise-personal-records`
**Date**: 2026-11-30

## Decision 1: Reuse the current session-detail API and page

**Decision**: Continue using `GET /api/sessions/{sessionId}` and `/history/session?id=...`. Extend each exercise result with a row-specific `isRecordWeight` boolean, alongside the existing exercise-level record response. No endpoint, response round trip, or persistent browser state is needed.

**Rationale**: Feature 037 already added exercise record status and record weight to the session-detail response. The TypeScript model and page render workout-total records but omit exercise-record presentation. Extending that response-to-view path avoids duplicate record calculation and keeps revisit behavior available on the existing history page.

**Alternatives considered**:

- Add an exercise-history or PR endpoint: rejected because the requested page already receives the record state for each exercise.
- Calculate PRs in the browser: rejected because the browser does not receive all relevant history and would duplicate authoritative API logic.
- Persist a browser flag to prevent repeated celebration: rejected because the requirement explicitly calls for confetti on every page visit.

**Evidence**: `SessionDetailResponseBuilder` in `src/WorkoutTracker.Api/Program.cs`, `SessionExerciseWithPrevious` and `renderDetailTable` in `src/WorkoutTracker.Web/wwwroot/ts/pages/session-detail.ts`, and the session-detail Playwright tests in `src/WorkoutTracker.E2ETests/E2E/WorkoutHistoryTests.cs`.

## Decision 2: Reclassify exercise PRs from current chronological history

**Decision**: After a session edit or deletion, enqueue only affected exercise IDs for durable chronological reclassification. A worker processes at most 250 projections per transaction in ascending `(CompletedAt, WorkoutSessionId)` order. Affected statuses remain unavailable while work is pending, preventing partially updated projections from being shown as current. An idempotent rollout scan similarly reconciles existing histories in bounded batches.

**Rationale**: The current `WorkoutRecordFactManager` maintains per-exercise heads and current contributions, but its edit/delete paths do not update previously stored exercise record statuses. Feature 037 treats those results as event-time snapshots; Issue #194 explicitly requires exercise record labels to remain accurate when history changes. Durable bounded work avoids history-sized request transactions while session-keyed reads remain bounded; pending statuses are suppressed until the full affected timeline is current.

**Alternatives considered**:

- Keep the event-time status after edit/delete: rejected because stale records can remain on the page after the source weight changes or disappears.
- Recalculate all exercise histories inside the edit/delete request transaction: rejected because work grows with total history and would violate the constitution's bounded-work requirement.
- Rebuild unrelated exercises whenever any session changes: rejected because record comparisons are independent by exercise.

**Ordering and comparison rules**: The first valid weight for an exercise is its initial record only when no earlier malformed nonempty weight prevents comparison. Each later session compares its highest numeric weight with the strictly lower-or-equal prior maximum; ties are not records. Missing weights are skipped. A malformed current or prior value prevents a provable record until the affected history is corrected or removed.

**Evidence**: `WorkoutRecordFactManager.RefreshSessionContributionsAsync` and `RebuildHeadsAsync` in `src/WorkoutTracker.Api/WorkoutRecordFactManager.cs`; edit/delete transaction call sites in `src/WorkoutTracker.Api/Program.cs`; existing projections in `src/WorkoutTracker.Infrastructure/Data/Models/ExerciseRecordProjection.cs`.

## Decision 3: Keep workout-total record behavior unchanged

**Decision**: Limit chronological reclassification, exercise badges, and confetti triggers to exercise personal records. Preserve workout-total record projections and event-time behavior as specified by feature 037.

**Rationale**: Issue #194 defines record comparisons per exercise and requires a badge beside the exercise weight that holds the PR. Workout-total records compare different data and are a separately specified feature. Keeping them unchanged avoids expanding the request or changing existing summary semantics.

**Alternatives considered**:

- Recompute workout-total record history too: deferred because the new issue's user journey and specific indicator are exercise-weight records; changing the separate workout-total contract would broaden scope.
- Trigger confetti for a workout-total record without an exercise PR: rejected for this feature because the celebration is tied to pages containing the exercise PRs being introduced here.

**Evidence**: Issue #194 acceptance criteria and feature 037's API/UI contracts.

## Decision 4: Use an accessible badge beside the exercise weight

**Decision**: Render a trophy emoji beside rows whose API-projected `isRecordWeight` is true, with the accessible name and tooltip “Personal record”. Do not show a badge for `not-record`, `unavailable`, or pending rows.

**Rationale**: The requirement asks for a visible mark beside the particular weight and must remain understandable without color or animation. Exercise-level status is repeated for duplicate exercise rows, so the API determines exact decimal equality between each source `LoggedWeight` and the session's `RecordWeight`.

**Alternatives considered**:

- Put PR state only in the workout summary: rejected because it does not identify which exercise weight established the record.
- Use a trophy without an accessible name: rejected because screen-reader users need the record status communicated.

**Evidence**: Existing table semantics and record response shape in `session-detail.ts` and `Program.cs`; project accessibility patterns use visible labels and `aria-live` only for status messages.

## Decision 5: Use a local, finite CSS animation and honor reduced motion

**Decision**: Create a bounded decorative confetti overlay in the existing session-detail page and animate it with local CSS keyframes. Check `prefers-reduced-motion` before creating the overlay and also disable animation in the corresponding CSS media query. Mark the overlay `aria-hidden`, ignore pointer events, and remove it when finished.

**Rationale**: The project has no confetti library or current animation dependency, and the behavior is a small one-shot effect. The browser's motion preference can be honored without sending preference or workout data anywhere or adding a package.

**Alternatives considered**:

- Add an animation package: rejected as unnecessary dependency and payload for a single short effect.
- Use canvas or a continuous animation loop: rejected because bounded CSS particles need no drawing loop or runtime updates.
- Rely only on a CSS media query: rejected because reduced-motion users should not receive unnecessary decorative DOM or animation setup.

**Evidence**: `src/WorkoutTracker.Web/package.json` has no runtime dependency for animation; existing page status and styling patterns are in `session-detail.ts` and `styles.css`.

No external technology research or unresolved requirement is needed. Implementation validates motion behavior in Playwright, row-level matching with mixed duplicate weights, and bounded reconciliation performance against the success criteria.
