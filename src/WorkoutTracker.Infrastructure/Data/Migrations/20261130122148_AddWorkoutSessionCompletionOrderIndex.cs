using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkoutTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkoutSessionCompletionOrderIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_workout_sessions_completed_at_workout_session_id",
                schema: "workout_tracker",
                table: "workout_sessions",
                columns: ["completed_at", "workout_session_id"]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_workout_sessions_completed_at_workout_session_id",
                schema: "workout_tracker",
                table: "workout_sessions");
        }
    }
}
