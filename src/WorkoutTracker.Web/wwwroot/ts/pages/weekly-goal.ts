export function render(container: HTMLElement): void {
  container.innerHTML = `
    <div class="weekly-goal-page">
      <h1 id="weekly-goal-title" class="weekly-goal-page__title">Weekly goal</h1>
      <section class="weekly-goal" id="weekly-goal" aria-labelledby="weekly-goal-title">
        <p id="weekly-goal-status" role="status" aria-live="polite">Loading weekly progress…</p>
        <div id="weekly-goal-result" hidden>
          <p id="weekly-goal-count"></p>
          <progress id="weekly-goal-progress" aria-label="Weekly workout progress" aria-describedby="weekly-goal-count"></progress>
          <p id="weekly-goal-streak"></p>
          <p id="weekly-goal-longest-streak"></p>
        </div>
        <div id="weekly-goal-editor" hidden>
          <label for="weekly-goal-input">Weekly goal</label>
          <input id="weekly-goal-input" type="number" min="1" max="2147483647" step="1" inputmode="numeric" aria-describedby="weekly-goal-input-error">
          <p id="weekly-goal-input-error" class="workout-form__error" role="alert" hidden></p>
          <div class="weekly-goal__actions">
            <button type="button" class="weekly-goal__action" id="weekly-goal-save">Save goal</button>
            <button type="button" class="weekly-goal__action" id="weekly-goal-cancel">Cancel</button>
          </div>
        </div>
        <button type="button" class="weekly-goal__action" id="weekly-goal-retry" hidden>Retry weekly progress</button>
      </section>
      <button type="button" class="session-detail__edit weekly-goal__edit" id="weekly-goal-edit" hidden>Edit weekly goal</button>
    </div>
  `;

  initWeeklyGoal();
}

interface WeeklySummary {
  readonly status: "complete";
  readonly currentWeek: {
    readonly completedSessions: number;
    readonly goal: number;
    readonly goalMet: boolean;
  };
  readonly completedWeekStreak: number;
  readonly longestCompletedWeekStreak: number;
}

function initWeeklyGoal(): void {
  const card = document.getElementById("weekly-goal")!;
  const status = document.getElementById("weekly-goal-status")!;
  const result = document.getElementById("weekly-goal-result")!;
  const count = document.getElementById("weekly-goal-count")!;
  const streak = document.getElementById("weekly-goal-streak")!;
  const longestStreak = document.getElementById("weekly-goal-longest-streak")!;
  const progress = document.getElementById("weekly-goal-progress") as HTMLProgressElement;
  const editor = document.getElementById("weekly-goal-editor")!;
  const input = document.getElementById("weekly-goal-input") as HTMLInputElement;
  const error = document.getElementById("weekly-goal-input-error")!;
  const edit = document.getElementById("weekly-goal-edit") as HTMLButtonElement;
  const save = document.getElementById("weekly-goal-save") as HTMLButtonElement;
  const retry = document.getElementById("weekly-goal-retry")!;
  let generation = 0;
  let savedGoal = 3;

  const showError = (message: string): void => {
    status.textContent = message;
    retry.hidden = false;
  };
  const load = async (): Promise<void> => {
    const active = ++generation;
    result.hidden = true;
    edit.hidden = true;
    retry.hidden = true;
    status.textContent = "Loading weekly progress…";
    try {
      const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;
      if (!zone) throw new Error("Time zone unavailable");
      let token: string | undefined;
      let restarts = 0;
      const seen = new Set<string>();
      while (document.contains(card) && active === generation) {
        const query = new URLSearchParams({ timeZone: zone });
        if (token) query.set("continuation", token);
        const response = await fetch(`/api/workout-goals/weekly?${query}`);
        if ((response.status === 409 || response.status === 410) && restarts < 2) {
          restarts++;
          token = undefined;
          seen.clear();
          continue;
        }
        if (!response.ok) throw new Error("Summary request failed");
        const data: WeeklySummary | { status: "pending"; continuation: string } = await response.json();
        if (!document.contains(card) || active !== generation) return;
        if (response.status === 202 && data.status === "pending" && data.continuation && !seen.has(data.continuation)) {
          status.textContent = "Calculating weekly progress…";
          token = data.continuation;
          seen.add(token);
          continue;
        }
        if (response.status !== 200 || data.status !== "complete" ||
            !Number.isSafeInteger(data.currentWeek?.completedSessions) || data.currentWeek.completedSessions < 0 ||
            !Number.isSafeInteger(data.currentWeek.goal) || data.currentWeek.goal < 1 ||
            data.currentWeek.goal > 2147483647 || typeof data.currentWeek.goalMet !== "boolean" ||
            data.currentWeek.goalMet !== (data.currentWeek.completedSessions >= data.currentWeek.goal) ||
            !Number.isSafeInteger(data.completedWeekStreak) ||
            data.completedWeekStreak < 0 || !Number.isSafeInteger(data.longestCompletedWeekStreak) ||
            data.longestCompletedWeekStreak < data.completedWeekStreak) throw new Error("Invalid summary");
        savedGoal = data.currentWeek.goal;
        count.textContent = `${data.currentWeek.completedSessions} of ${savedGoal} workouts this week`;
        progress.max = savedGoal;
        progress.value = Math.min(data.currentWeek.completedSessions, savedGoal);
        streak.textContent = `${data.completedWeekStreak} completed ${data.completedWeekStreak === 1 ? "week" : "weeks"} in a row`;
        longestStreak.textContent = `Longest streak: ${data.longestCompletedWeekStreak} completed ${data.longestCompletedWeekStreak === 1 ? "week" : "weeks"}`;
        status.textContent = data.currentWeek.goalMet ? "Weekly goal met" : "";
        result.hidden = false;
        edit.hidden = !editor.hidden;
        return;
      }
    } catch {
      if (document.contains(card) && active === generation)
        showError("Could not load weekly progress. Try again.");
    }
  };
  edit.addEventListener("click", () => {
    input.value = String(savedGoal);
    error.hidden = true;
    input.removeAttribute("aria-invalid");
    editor.hidden = false;
    edit.hidden = true;
    input.focus();
  });
  document.getElementById("weekly-goal-cancel")!.addEventListener("click", () => {
    editor.hidden = true;
    edit.hidden = result.hidden;
    if (!edit.hidden) edit.focus();
  });
  const saveGoal = async (): Promise<void> => {
    if (save.disabled) return;
    const value = input.value.trim();
    const goal = Number(value);
    if (!/^\d+$/.test(value) || !Number.isSafeInteger(goal) || goal < 1 || goal > 2147483647) {
      error.textContent = "Enter a whole number from 1 to 2,147,483,647.";
      error.hidden = false;
      input.setAttribute("aria-invalid", "true");
      return;
    }
    error.hidden = true;
    input.removeAttribute("aria-invalid");
    save.disabled = true;
    try {
      const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
      if (!timeZone) throw new Error("Time zone unavailable");
      const response = await fetch("/api/workout-goals/weekly", {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ goal, timeZone }),
      });
      if (!response.ok) throw new Error("Goal save failed");
      editor.hidden = true;
      await load();
      if (document.contains(card)) {
        if (!edit.hidden) edit.focus();
        else if (!retry.hidden) retry.focus();
      }
    } catch {
      if (document.contains(card)) showError("Could not save your goal. Try again.");
    } finally {
      save.disabled = false;
    }
  };
  save.addEventListener("click", () => void saveGoal());
  input.addEventListener("keydown", event => {
    if (event.key === "Enter") void saveGoal();
  });
  retry.addEventListener("click", () => void load());
  void load();
}
