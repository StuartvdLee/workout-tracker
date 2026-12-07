using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkoutTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExerciseRecordReclassificationJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "exercise_record_reclassification_jobs",
                schema: "workout_tracker",
                columns: table => new
                {
                    exercise_id = table.Column<Guid>(type: "uuid", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    last_completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_session_id = table.Column<Guid>(type: "uuid", nullable: true),
                    prior_maximum_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    prior_malformed_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exercise_record_reclassification_jobs", x => x.exercise_id);
                    table.ForeignKey(
                        name: "fk_exercise_record_reclassification_jobs_exercises_exercise_id",
                        column: x => x.exercise_id,
                        principalSchema: "workout_tracker",
                        principalTable: "exercises",
                        principalColumn: "exercise_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "exercise_record_reconciliation_states",
                schema: "workout_tracker",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    is_initial_scan_complete = table.Column<bool>(type: "boolean", nullable: false),
                    last_exercise_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exercise_record_reconciliation_states", x => x.id);
                });

            migrationBuilder.InsertData(
                schema: "workout_tracker",
                table: "exercise_record_reconciliation_states",
                columns: ["id", "is_initial_scan_complete", "last_exercise_id"],
                values: new object[] { (short)1, false, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "exercise_record_reclassification_jobs",
                schema: "workout_tracker");

            migrationBuilder.DropTable(
                name: "exercise_record_reconciliation_states",
                schema: "workout_tracker");
        }
    }
}
