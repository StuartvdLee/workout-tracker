using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // EF migration uses generated constant arrays.

namespace WorkoutTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWeeklyWorkoutGoals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "weekly_summary_continuations",
                schema: "workout_tracker",
                columns: table => new
                {
                    token = table.Column<Guid>(type: "uuid", nullable: false),
                    time_zone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    snapshot_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    current_week = table.Column<DateOnly>(type: "date", nullable: false),
                    current_goal = table.Column<int>(type: "integer", nullable: false),
                    current_count = table.Column<long>(type: "bigint", nullable: false),
                    processing_week = table.Column<DateOnly>(type: "date", nullable: false),
                    processing_count = table.Column<long>(type: "bigint", nullable: false),
                    streak = table.Column<long>(type: "bigint", nullable: false),
                    cursor_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cursor_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_weekly_summary_continuations", x => x.token);
                });

            migrationBuilder.CreateTable(
                name: "weekly_summary_revisions",
                schema: "workout_tracker",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_weekly_summary_revisions", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "weekly_workout_goal_changes",
                schema: "workout_tracker",
                columns: table => new
                {
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    changed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    goal = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_weekly_workout_goal_changes", x => x.revision);
                    table.CheckConstraint("ck_weekly_goal_positive", "goal > 0");
                });

            migrationBuilder.InsertData(
                schema: "workout_tracker",
                table: "weekly_summary_revisions",
                columns: new[] { "id", "revision" },
                values: new object[] { 1, 0L });

            migrationBuilder.CreateIndex(
                name: "ix_weekly_summary_continuations_expires_at",
                schema: "workout_tracker",
                table: "weekly_summary_continuations",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_weekly_workout_goal_changes_changed_at_revision",
                schema: "workout_tracker",
                table: "weekly_workout_goal_changes",
                columns: new[] { "changed_at", "revision" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "weekly_summary_continuations",
                schema: "workout_tracker");

            migrationBuilder.DropTable(
                name: "weekly_summary_revisions",
                schema: "workout_tracker");

            migrationBuilder.DropTable(
                name: "weekly_workout_goal_changes",
                schema: "workout_tracker");
        }
    }
}
