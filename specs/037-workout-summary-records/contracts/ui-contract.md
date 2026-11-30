# UI Contract: Post-Workout Summary

## Location and completion flow

Render the summary on the existing `/history/session?id=<sessionId>` page above its exercise detail table. Successful completion already navigates to this route; retain that flow and add a completion-context query flag only if needed to distinguish the immediate success announcement from a historical visit. The saved session detail API response supplies both the existing exercise information and the new summary data.

Do not add a separate summary page, endpoint call, or persistent browser state. Session detail opened from history shows the same results and workout-total record message but does not announce a new completion.

Historical record messages are event-time snapshots: they describe the record state when that workout was saved. Later edits or deletions update the current record heads for future completions but do not rewrite older session messages.

## Summary content

The page shows:

- Workout name and localized completion date.
- A celebratory completion message when reached directly after a successful save.
- Exercise count, completed-set count, total reps, and total weight moved.
- A workout total-weight record message, scoped to the current workout.

Do not render exercise-specific record callouts in the exercise table. The API may continue calculating exercise record states, but the session-detail UI only displays workout-total record messages.

Use existing session-detail typography, theme variables, page spacing, and BEM naming. Weight totals use the existing kg unit.
Show metric values above their descriptions, aligned across each row. Label the weight metric "Total weight moved (kg)" without appending the unit to its value. When a workout-total record is set, highlight this metric card, its value, and its label in gold in both light and dark themes; retain the explicit "New workout total record" message.

## Data states

- **Complete total**: Show the total with its unit.
- **Partial total**: Show the known subtotal and a visible text label such as “Partial total; some weights unavailable.”
- **Unavailable total**: Show an accessible unavailable marker, not zero.
- **Missing legacy set count**: Keep available session/exercise details visible; show set and rep totals as unavailable.
- **No exercises**: Show zero exercises and, when the set count is known, zero completed sets and reps; show weight as unavailable.
- **No record**: Do not display a record banner.
- **New workout-total record**: Highlight the total-weight metric card, its value, and its label in gold; retain explicit text (“New workout total record”) so color never replaces the message.
- **Unverifiable workout-total record**: Do not claim a record; make the comparison unavailable only when the user has a relevant summary value to inspect.
- **Loading/error**: Reuse the page's existing loading and error presentation. Never show stale summary values as if they belonged to the requested session.

## Accessibility and responsive behavior

- Keep all summary labels and values in reading order with semantic headings and labeled metric groupings.
- Announce the successful completion message in a polite status region; avoid moving focus unexpectedly. On direct navigation, the page heading and status communicate context.
- Workout-total record messages must be understandable as text by keyboard and screen-reader users and without color perception.
- Use existing text-only DOM rendering or HTML escaping for workout/exercise names.
- Keep the summary's key values readable without horizontal scrolling. Choose metric columns from the summary card's own width: one column at 15rem or narrower, two columns by default, and four columns at 40rem or wider. Labels may wrap between words but never split a word. The existing exercise table may retain its established responsive overflow behavior.
- Keep the gold record text readable against its background in light and dark themes; record state is also explicit in text and is never communicated by color alone. Preserve visible focus and avoid repeatedly announcing dynamic status text on ordinary history visits.
