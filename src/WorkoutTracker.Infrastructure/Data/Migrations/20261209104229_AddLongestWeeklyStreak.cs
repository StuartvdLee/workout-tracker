using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkoutTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLongestWeeklyStreak : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "current_streak_open",
                schema: "workout_tracker",
                table: "weekly_summary_continuations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "longest_streak",
                schema: "workout_tracker",
                table: "weekly_summary_continuations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.Sql("UPDATE workout_tracker.weekly_summary_revisions SET revision = revision + 1 WHERE id = 1");

            migrationBuilder.AddColumn<long>(
                name: "run_length",
                schema: "workout_tracker",
                table: "weekly_summary_continuations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE workout_tracker.weekly_summary_revisions SET revision = revision + 1 WHERE id = 1");

            migrationBuilder.DropColumn(
                name: "current_streak_open",
                schema: "workout_tracker",
                table: "weekly_summary_continuations");

            migrationBuilder.DropColumn(
                name: "longest_streak",
                schema: "workout_tracker",
                table: "weekly_summary_continuations");

            migrationBuilder.DropColumn(
                name: "run_length",
                schema: "workout_tracker",
                table: "weekly_summary_continuations");
        }
    }
}
