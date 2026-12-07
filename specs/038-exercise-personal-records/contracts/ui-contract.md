# UI Contract: Exercise Personal Records

## Location

Display exercise PR state in the existing `/history/session?id=<sessionId>` detail table. Place a visible trophy emoji beside the corresponding exercise weight in the `Weight (kg)` cell, using `.session-detail__exercise-record` for the badge. Do not move exercise record identification to the workout-total summary.

Show the badge only when the row's `isRecordWeight` is `true`. Do not infer the row from the exercise-level status because the same exercise may have multiple logged weights in one workout. Equal maximum rows may each receive the badge; lower, missing, malformed, and pending rows must not.

## Accessibility and visual behavior

- The trophy has the accessible name “Personal record” and a matching tooltip; it replaces the visible “PR” text.
- Do not rely on color, animation, or motion to communicate record status.
- Preserve native table semantics and use existing session-detail theme tokens and spacing.
- Render exercise names and weight values using the page's existing safe escaping/text behavior.
- The animation overlay is decorative (`aria-hidden="true"`), has no focusable content, ignores pointer events, and does not shift page layout or obscure essential controls.

## Confetti behavior

- Trigger a brief confetti animation after session detail data has loaded if at least one exercise has `exerciseRecord.status === "record"` and the history is not pending reconciliation.
- Trigger it on every page open/reload, including repeat visits. Do not persist a "celebrated" value in local/session storage or suppress the animation based on previous visits.
- Do not trigger it when the session has no exercise PR. A workout-total record alone does not qualify for this feature.
- When `prefers-reduced-motion: reduce` is active, create no animated confetti; keep the trophy visible.
- Remove the finite animation elements when the effect completes.

## Page states

- **Loading/error/not found**: retain existing session-detail page behavior; no badge or animation before a valid session response is rendered.
- **Record**: show the badge beside the weight and play confetti unless reduced motion is active.
- **Not a record/unavailable/pending/no exercise rows**: show no PR badge and no confetti.
- **Edit mode**: do not show record badges beside editable values. After a successful save, render the updated session data and its recalculated exercise-record status; do not replay confetti merely because an edit was saved.
- **Historical revisit**: use the API's current-history classification and replay confetti if any exercise is still a record.

## Responsive behavior

Keep the badge within the existing weight cell and avoid introducing page-level horizontal overflow. The confetti overlay must be viewport-bounded and must not alter table or summary geometry.
