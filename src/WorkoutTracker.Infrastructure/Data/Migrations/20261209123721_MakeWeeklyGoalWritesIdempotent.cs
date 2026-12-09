using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkoutTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class MakeWeeklyGoalWritesIdempotent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "operation_id",
                schema: "workout_tracker",
                table: "weekly_workout_goal_changes",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE workout_tracker.weekly_workout_goal_changes SET operation_id = gen_random_uuid()");

            migrationBuilder.AlterColumn<Guid>(
                name: "operation_id",
                schema: "workout_tracker",
                table: "weekly_workout_goal_changes",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_weekly_workout_goal_changes_operation_id",
                schema: "workout_tracker",
                table: "weekly_workout_goal_changes",
                column: "operation_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_weekly_workout_goal_changes_operation_id",
                schema: "workout_tracker",
                table: "weekly_workout_goal_changes");

            migrationBuilder.DropColumn(
                name: "operation_id",
                schema: "workout_tracker",
                table: "weekly_workout_goal_changes");
        }
    }
}
