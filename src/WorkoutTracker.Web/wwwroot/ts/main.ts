import { registerRoute, init } from "./router.js";
import { initSidebar } from "./sidebar.js";
import { initTheme } from "./theme.js";
import { render as renderHome } from "./pages/home.js";
import { render as renderWorkouts } from "./pages/workouts.js";
import { render as renderExercises } from "./pages/exercises.js";
import { render as renderMuscles } from "./pages/muscles.js";
import { render as renderHistory } from "./pages/history.js";
import { render as renderActiveSession } from "./pages/active-session.js";
import { render as renderSessionDetail } from "./pages/session-detail.js";
import { render as renderStatistics } from "./pages/statistics.js";
import { render as renderWeeklyGoal } from "./pages/weekly-goal.js";

function initializeApp(): void {
  registerRoute("/", renderHome);
  registerRoute("/workouts", renderWorkouts);
  registerRoute("/exercises", renderExercises);
  registerRoute("/muscles", renderMuscles);
  registerRoute("/history", renderHistory);
  registerRoute("/statistics", renderStatistics);
  registerRoute("/weekly-goal", renderWeeklyGoal);
  registerRoute("/active-session", renderActiveSession);
  registerRoute("/history/session", renderSessionDetail);

  initSidebar();
  initTheme();
  init();
}

document.addEventListener("DOMContentLoaded", initializeApp);
