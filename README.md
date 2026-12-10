# workout-tracker

A fitness application for tracking workouts and exercise progress. Built with C# / .NET 10, vanilla TypeScript, and .NET Aspire.

## Features

- **Exercises** — Create and manage exercises with muscle group tagging
- **Planned Workouts** — Build reusable workout templates from your exercise library (create, edit, delete)
- **Workout Logging** — Select 3 or 5 sets before starting a planned workout, log weight and effort, and change exercise order from anywhere while scrolling
- **Workout Recovery** — Progress is saved in the same browser profile and restored after a refresh. Use Resume workout to continue, or explicitly discard it; retry if storage or completion fails.
- **Previous Performance** — See weight, effort, and sets from each exercise's latest comparable session while training
- **Workout History** — View completed workouts with current and previous weight, sets, and effort, and edit the session-wide sets value
- **Exercise Personal Records** — A trophy marks each record weight, with confetti when viewing a record unless reduced motion is enabled
- **Workout Summary** — See totals after a workout, with new workout total-weight records highlighted in gold
- **Workout Statistics** — Review completed workout counts by local week, month, or year, plus average workouts per period since your first recorded workout
- **Weekly Goals and Streaks** — Use the Weekly goal sidebar page to set a weekly target and see this week's progress, current completed-week streak, and longest completed-week streak
- **Workout Stats Graph** — Chart a workout's history by overall session effort or by individual exercise, with each session's sets shown as background bars behind the weight and effort lines

Sessions created before sets tracking was introduced remain supported. Their sets values are shown with the standard no-data marker in history, omitted from active-workout previous-performance summaries, and left without a bar in the stats graph.

Workout drafts stay on the device and require browser storage and Web Locks. Starting a workout when an editable draft already exists offers a choice to resume it or discard it before using the new selections. Incomplete weight entries are not saved and must be corrected before completion. A completion interrupted by a lost response must be retried with the saved draft; it is not duplicated. Completion receipts and rejection fences remain in the database even if the corresponding history entry is deleted.

Weekly goals accept whole numbers from 1 to 2,147,483,647 and default to 3. Weeks run from Monday to Monday in the browser's time zone; only completed sessions count. A completed week's target is the goal in effect before that week ended in that zone, so later changes do not rewrite it. The longest streak is the largest run of consecutive completed weeks meeting their targets; the unfinished current week is excluded. Long histories may briefly show a calculation-in-progress state while the exact streaks are calculated.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Aspire CLI 17.0.0](https://aspire.dev/get-started/install-cli/) (required to build and run the AppHost)
- [Node.js](https://nodejs.org/) (for TypeScript compilation)
- [Docker](https://www.docker.com/) (required for PostgreSQL via .NET Aspire)

## Getting Started

Install the matching Aspire CLI and ensure `~/.dotnet/tools` is on your PATH:

```bash
dotnet tool install --global Aspire.Cli --version 17.0.0
```

### Local secrets (first-time setup)

The AppHost requires a persistent PostgreSQL password stored in user secrets. Run this once from the `src/WorkoutTracker.AppHost` directory:

```bash
dotnet user-secrets set "Parameters:postgresPassword" "<your-dev-password>"
```

The password is stored locally and never committed to the repo.

Completion requests are limited to 1 MiB, 1,000 exercises and 1,000 characters per note. Retained receipts and rejection fences grow over time, so monitor database storage. At most 100 distinct rejection fences are recorded per operation and 10,000 in total; once a limit is reached, new invalid attempts remain locked until capacity is increased, while valid corrections can still complete. Do not delete fences to recover capacity.

```bash
cd src
dotnet run --project WorkoutTracker.AppHost
```

The Aspire AppHost will start a PostgreSQL container and apply migrations automatically in development mode.

## Testing

The end-to-end tests use Playwright's Chromium and WebKit browsers:

```bash
npm --prefix src/WorkoutTracker.Web ci
npm --prefix src/WorkoutTracker.Web run build
dotnet build src/WorkoutTracker.E2ETests/WorkoutTracker.E2ETests.csproj
node src/WorkoutTracker.E2ETests/bin/Debug/net10.0/.playwright/package/cli.js install chromium webkit
dotnet test --project src/WorkoutTracker.E2ETests/WorkoutTracker.E2ETests.csproj --no-build
```

On Linux, add `--with-deps` to the Playwright install command to install browser system dependencies.

## Issue-driven Spec Kit factory

The reviewable factory configuration is in `.github/workflows/issue-spec-factory.yml`
and `.github/agents/spec-factory.agent.md`. It is **off by default**. Cloud
Automations are unavailable for this public repository, so the factory uses
GitHub Actions to assign issues to Copilot cloud agent instead.

Once enabled, new issues **created by @StuartvdLee** are assigned to Copilot.
Copilot creates an isolated working branch and draft PR from the default branch,
runs **specify → plan → tasks → analyze**, separately fixes CRITICAL/HIGH artifact
findings, and repeats analysis to verify the fixes. Planning cites previous spec
plans and checks their decisions against current code. It stops before
implementation, merging, or closing the issue. Generated context stays inside
the new feature directory rather than changing shared agent instructions; a
changed-path check gates the ready handoff.

The PR contains the spec, plan, tasks, design outputs, numbered analysis reports,
remediation history, and `review-summary.md`. `READY FOR SPEC REVIEW` requires zero
remaining CRITICAL/HIGH findings. Unanswerable questions, stage failures, or
findings remaining after three remediation passes produce `BLOCKED` instead.
Copilot's normal end-of-session review request notifies you; enable GitHub
web/email notifications for review requests. A dispatch failure mentions you in
the source issue with the workflow-run link. Assignment success alone does not
mean artifacts are ready.

### Activation after reviewing this branch

1. Enable Copilot cloud agent for this repository and your account. Merge the
   factory configuration into the default branch only after reviewing it.
2. Add the Actions secret `SPEC_FACTORY_TOKEN`: a user token authorized for this
   repository, owned by the account with Copilot access. GitHub's documented
   fine-grained token permissions for issue assignment are metadata read plus
   **Actions, Contents, Issues, and Pull requests: read/write**. A classic PAT
   requires `repo`. Prefer a repository-scoped, expiring fine-grained PAT. The
   workflow's `GITHUB_TOKEN` and GitHub App installation tokens cannot launch
   Copilot on your behalf. Never put the PAT in an issue, file, or agent prompt.
3. Set the Actions variable `SPEC_FACTORY_FUSION_STANDARD_MODEL` to the **verified
   API model ID for Copilot Fusion - Standard** available to your account. The
   current public assignment documentation exposes `agent_assignment.model` but
   does not document a Fusion Standard ID. No ID or mapping from `auto` has been
   verified for this setup. Obtain the exact supported ID from GitHub before
   activation; a UI display name is not necessarily an API ID. The dispatcher
   sends this value explicitly and never retries with Auto or another model.
   The factory keeps every stage in that session without separately modeled
   subagents. Do not enable it if the requested model cannot be selected through
   your account's assignment API.
4. Set the Actions variable `SPEC_FACTORY_ENABLED` to `true`. Until this is set,
   both automatic and manual dispatch are skipped. To disable, remove the
   variable or set it to `false`.

Use the **Issue Spec Factory** workflow's manual `issue_number` input for an
existing open issue after activation. New-issue events are not replayed. Only
@StuartvdLee may manually dispatch, and issues by other authors are ignored.
Issues already assigned to Copilot are skipped, including workflow reruns, to
avoid duplicate sessions. Inspect existing sessions before deliberately removing
the assignment and manually retrying. No issue is dispatched, token created, or
live factory enabled merely by preparing this branch.

The assignment API is in public preview. Activation still requires a real
end-to-end check: create an issue after enabling, confirm its session uses
**Copilot Fusion - Standard**, and verify the artifact PR and review notification.
This has not been exercised by the local dispatcher tests.

Validate dispatcher behavior locally without credentials or network access:

```bash
node --test .github/scripts/issue-spec-factory.test.cjs
```

References: [Copilot issue assignment API](https://docs.github.com/en/copilot/how-tos/use-copilot-agents/cloud-agent/use-cloud-agent-via-the-api)
and [Copilot Fusion](https://docs.github.com/en/copilot/concepts/models/copilot-fusion).

## Database Migrations

The project uses [Entity Framework Core](https://learn.microsoft.com/ef/core/) with PostgreSQL for data persistence. Migrations are managed via the `dotnet ef` CLI tool.

### Setup

Install the EF Core tools (one-time):

```bash
dotnet tool install --global dotnet-ef
```

### Creating a New Migration

From the `src/` directory:

```bash
dotnet ef migrations add <MigrationName> \
  --project WorkoutTracker.Infrastructure \
  --startup-project WorkoutTracker.Api \
  --output-dir Data/Migrations
```

### Applying Migrations

**In development:** Migrations are applied automatically on startup when running via the Aspire AppHost.

**Manually (against a running database):**

```bash
dotnet ef database update \
  --project WorkoutTracker.Infrastructure \
  --startup-project WorkoutTracker.Api
```

### Reverting a Migration

The workout-completion fingerprint transition is forward-only: rolling it back could bypass retained rejection fences.

To revert the last applied migration:

```bash
dotnet ef database update <PreviousMigrationName> \
  --project WorkoutTracker.Infrastructure \
  --startup-project WorkoutTracker.Api
```

To remove the last migration (if not yet applied):

```bash
dotnet ef migrations remove \
  --project WorkoutTracker.Infrastructure \
  --startup-project WorkoutTracker.Api
```

### Database Schema

All tables are created under the `workout_tracker` schema in the PostgreSQL database.