# UI Contract: Weekly Goal Page

Display the weekly goal on `/weekly-goal`, separate from the home page. The last sidebar item links to it with a target icon and an active-page indication. Direct navigation, reload, keyboard access, and mobile sidebar navigation must work. The workout-selection form, last-workout hint, and saved-draft controls remain on the home page.

## Display

- Show the actual current-week count and goal, for example “5 of 3 workouts this week”.
- Expose a semantic progress indicator with maximum equal to the goal and current value `min(completedSessions, goal)`. Its accessible description and visible text include the actual count even when it exceeds the goal.
- Show the completed-week streak separately from current-week progress, including when the current goal is met.
- Show the longest run of qualifying completed weeks separately from the current streak. Both exclude the unfinished current week.
- Provide an accessible edit action and labeled whole-number input for goals from 1 through 2,147,483,647.
- Place the “Edit weekly goal” action below and outside the summary block containing the streaks. Match the full-width blue “Edit session” button, including its text label, focus, and hover styling.

## Interaction and states

1. On weekly goal page entry, request the summary using the browser's current IANA time zone.
2. While the API reports `pending`, show an explicit calculation-in-progress state and follow its continuation. Do not show a partial count or streak as final. On revision/week change or token expiry/consumption, automatically restart from a fresh request at most twice per page load or goal save; after that show an actionable retry error.
3. Save a valid goal with the time zone; on success start a fresh summary calculation. Each completed week retains the goal effective immediately before that time-zone-specific week ended.
4. Reject invalid or out-of-range values with associated feedback and preserve the last valid goal. The API independently enforces the same rule.
5. On load/save failure, show an actionable error and retry path; never turn failures into zero progress. The workout form and draft recovery remain available.
6. Hide the edit action while the summary is loading or pending, after a load error, and while the editor is open. Show it when an exact summary is ready and the editor is closed; cancel closes the editor, and a successful save reloads the summary.

Distinguish loading, calculation pending, ready, current-goal-met, empty history, invalid input, and load/save error. Use text as well as color, visible focus, keyboard interaction, and narrow-screen layout. The progress control and input must have accessible names and error descriptions.
