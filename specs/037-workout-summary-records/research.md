# Research: Post-Workout Summary and Personal Records

**Feature**: `037-workout-summary-records`
**Date**: 2026-11-30

## Decision 1: Extend the existing session-detail flow

**Decision**: Add summary and record data to the existing `GET /api/sessions/{sessionId}` response, and render it on the existing `/history/session?id=...` page. Preserve the completion flow's existing navigation to that detail page; add only a success-context query flag if needed to announce immediate completion.

**Rationale**: The successful active-workout flow already navigates to session detail after the completion POST. The existing response already provides the workout name, completion date, sets, and logged exercises. Reusing the route avoids another summary endpoint and an extra network request while also making the summary available when revisiting a saved session.

**Alternatives considered**:
- Create a separate summary page or endpoint: rejected because the completed session detail is already the completion destination and the extra route/request duplicates existing data flow.
- Store a duplicate summary as a second source of truth: rejected because it would need edit/delete synchronization. The selected record facts are normalized query indexes only and are transactionally derived from source sessions.
- Return only a summary from the completion POST: rejected because retry/replay receipts and historical detail use the existing GET contract, and the detail page still needs the session's exercise rows.

**Evidence**: `active-session.ts` navigates to `/history/session?id=...` after successful completion; `SessionDetailResponseBuilder` already reads session details. See `src/WorkoutTracker.Web/wwwroot/ts/pages/active-session.ts`, `src/WorkoutTracker.Api/Program.cs`, and prior plan [014](../014-workout-history-detail-page/plan.md).

## Decision 2: Derive summary values from existing records

**Decision**: Treat the session-level `WorkoutSession.Sets` as the number of sets for each saved exercise and `LoggedExercise.LoggedWeight` as that exercise's per-set weight. Each set represents 10 reps. Calculate completed sets as saved exercise entries multiplied by the session set count; calculate reps as completed sets multiplied by 10; calculate moved weight as the sum of each usable per-set weight multiplied by sets and 10. Use decimal arithmetic for weights. Summary values continue to be calculated from source session data; only normalized record-query facts are persisted.

**Rationale**: Feature 032 deliberately stores one nullable set count at session level and preserves nullable legacy sessions. The active-workout completion request already includes that session set count and one weight per exercise. The existing structure therefore expresses the requested calculations without adding a per-set table or duplicating set data.

**Alternatives considered**:
- Add individual set records: rejected because this feature assumes a uniform session-wide set count and existing records contain one weight per exercise; no requirement calls for per-set entry.
- Treat missing sets or weights as zero: rejected because that fabricates results and could create false personal records.
- Parse all weights as floating-point: rejected because decimal arithmetic is appropriate for the existing decimal weight inputs and avoids avoidable binary rounding.

**Evidence**: `WorkoutSession.Sets`, `LoggedExercise.LoggedWeight`, and the completion payload are already present. See `src/WorkoutTracker.Infrastructure/Data/Models/WorkoutSession.cs`, `LoggedExercise.cs`, and `src/WorkoutTracker.Web/wwwroot/ts/pages/active-session.ts`; prior plan [032](../032-workout-sets-selection/plan.md).

## Decision 3: Keep partial, unavailable, and incomparable data distinct

**Decision**: A null/blank weight is missing data; it contributes no invented value. If some weights are usable, show a labeled partial weight total; if none are usable, show the total as unavailable. If session sets are missing, retain available exercise details but mark set count, reps, and total weight moved unavailable. A nonblank legacy weight that cannot be parsed is not silently discarded for record claims: mark the relevant comparison incomplete and avoid asserting a record that cannot be proven.

**Rationale**: Legacy sessions have nullable set counts and weights are stored as text. Clear status prevents the UI from presenting incomplete calculations as exact zeroes or unsupported records. Current text-rendering conventions already show unavailable fields without replacing them with fabricated values.

**Alternatives considered**:
- Display zero for missing weight or sets: rejected because zero is a value, not evidence that no weight was moved.
- Show an unlabeled partial sum: rejected because it can be mistaken for the complete workout total.
- Claim a record against only parseable prior values when a nonblank legacy value is malformed: rejected because that value cannot be proven lower than the current result.

**Evidence**: `WorkoutSession.Sets` is nullable; the detail page renders unavailable values with a no-data marker; exercise weight is stored as a nullable string. See `WorkoutSession.cs`, `LoggedExercise.cs`, and `session-detail.ts`.

## Decision 4: Use separate, complete-history personal-record comparisons

**Decision**: For an exercise record, compare the current highest usable per-set weight with prior recorded weights for the same exercise across all workouts. For a workout-total record, compare only complete session totals sharing the same planned workout identity. Require a strictly higher current result. If prior same-workout sessions contain incomplete totals or relevant exercise history contains a nonblank unparseable weight, report the comparison as unavailable instead of claiming a record.

**Rationale**: Exercise records explicitly span workout identities, while workout totals must never cross workout boundaries. The existing `PreviousExerciseDataSelector` is intentionally scoped to the same planned workout and scans at most 200 sessions for “previous performance”; it cannot establish an all-history maximum. A dedicated record calculation is required to meet the spec without changing the existing previous-value behavior.

**Alternatives considered**:
- Reuse the latest-usable previous-exercise selector: rejected because it returns one recent comparison, is same-workout-only, and caps its scan at 200.
- Compare workout totals across all sessions: rejected because different workouts have different exercise sets and the spec forbids those comparisons.
- Treat an incomplete prior total as lower than the current total: rejected because the missing value could make the earlier session's total higher.
- Read and materialize every matching history row on each detail request: rejected because request work and application memory grow with history size.

**Evidence**: `PreviousExerciseDataSelector.MaxSessionsToScan` is 200 and `SessionDetailResponseBuilder` filters prior values by `PlannedWorkoutId` in `src/WorkoutTracker.Api/Program.cs`; prior plans [032](../032-workout-sets-selection/plan.md) and [036](../036-add-workout-statistics-dashboard/plan.md).

## Decision 5: Bound history reads with normalized indexed facts

**Decision**: Maintain per-session record projections and per-key record heads. Each session projection stores its record outcome as of completion; exercise and workout heads store the current highest numeric value plus malformed/incomplete counts. Keep indexed per-session contributions so a head can be repaired with a top-value lookup when its maximum is edited or deleted. Serialize concurrent updates to shared heads in a transaction, locking keys in deterministic order. Record results on a detail request come only from projections keyed to the requested session. The existing previous-performance feature separately queries up to 200 earlier sessions of the same workout; it is retained for compatibility and does not determine record states.

**Rationale**: All-time correctness cannot use a fixed recent-session cap, but record results do not need to rescan history. A new completion compares against a bounded number of per-key heads, stores its event-time outcome, and updates those heads in the same transaction. Serialized head updates prevent concurrent completions from comparing against stale maxima. Normalized numeric contributions preserve missing/malformed states. Source sessions remain authoritative; projections and heads are derived and rebuildable.

**Alternatives considered**:
- Download all session history to the browser: rejected because it transfers unnecessary data and duplicates server-side history processing.
- Use a fixed 200-session cap: rejected because a record older than the cap would be missed.
- Recompute a persistent all-time aggregate per detail request: rejected because request work would grow with history size.

**Migration and freshness**: Backfill projections chronologically in idempotent bounded batches before enabling record results. Completion updates projections and heads atomically. Session edits/deletes update the affected session projection and per-key heads; if the removed contribution held a head maximum, obtain the replacement using an indexed top-value lookup. Planned-workout deletion detaches source sessions under the existing relationship; retain total projections and heads as event-time snapshots, which cannot match a new session for the deleted identity. Past record outcomes are not retroactively rewritten; updated heads govern future completions.

**Verification**: Run the 100-trial, 1,000-session user-facing performance test and inspect `EXPLAIN (ANALYZE, BUFFERS)` for session-keyed record reads and head maintenance at 1,000, 10,000, and 100,000 historical sessions. The existing previous-performance query remains bounded at 200 earlier same-workout sessions and must be measured separately; it is not an all-history record scan. Reject any head-repair plan that scans historical contributions; record plans, rows, buffers, and latency in the quickstart results.

**Evidence**: Existing API/session-detail and dashboard designs project only required data and measure seeded history workloads; see prior plan [036](../036-add-workout-statistics-dashboard/plan.md) and [quickstart](../036-add-workout-statistics-dashboard/quickstart.md).

## Decision 6: Reuse existing validation and presentation patterns

**Decision**: Keep request and authorization scope unchanged, use existing API error behavior and escaped/text-only rendering, and add summary states and record labels within the session-detail page's existing responsive BEM styles. Validate layout and assistive-technology output in Playwright.

**Rationale**: This preserves the established page, theme, and history access model. Existing feature 014 defines the session-detail contract; feature 033 establishes real-browser verification for responsive layout; feature 036 establishes text-equivalent statistics and non-color communication.

**Alternatives considered**:
- Introduce a UI framework or chart library: rejected because the summary is a small set of values and existing styling is sufficient.
- Communicate records with color alone: rejected because the spec requires color-independent identification.
- Add a new identity or sharing mechanism: rejected because this feature does not change the existing history access boundary.

**Evidence**: Prior plans [014](../014-workout-history-detail-page/plan.md), [033](../033-sticky-exercise-column/plan.md), and [036](../036-add-workout-statistics-dashboard/plan.md).

## Implementation Notes

The implementation retains the pre-existing 200-session previous-performance query in the detail endpoint. The record-specific path uses session-keyed projections, but the original plan's stronger statement that the entire detail request performs no historical reads is not met. The frontend adapts summary columns to the card's container width, avoids splitting words, and highlights the total-weight metric in gold for a new workout-total record in both themes.

No unresolved product clarifications remain; performance and normal-startup verification are tracked as implementation/release gaps in [quickstart.md](./quickstart.md).
