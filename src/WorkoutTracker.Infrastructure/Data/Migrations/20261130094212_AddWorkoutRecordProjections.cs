using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WorkoutTracker.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkoutRecordProjections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "exercise_record_heads",
                schema: "workout_tracker",
                columns: table => new
                {
                    exercise_id = table.Column<Guid>(type: "uuid", nullable: false),
                    maximum_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    malformed_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exercise_record_heads", x => x.exercise_id);
                    table.ForeignKey(
                        name: "fk_exercise_record_heads_exercises_exercise_id",
                        column: x => x.exercise_id,
                        principalSchema: "workout_tracker",
                        principalTable: "exercises",
                        principalColumn: "exercise_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "exercise_record_projections",
                schema: "workout_tracker",
                columns: table => new
                {
                    workout_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    exercise_id = table.Column<Guid>(type: "uuid", nullable: false),
                    current_maximum_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    record_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    has_malformed_weight = table.Column<bool>(type: "boolean", nullable: false),
                    prior_maximum_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    prior_malformed_count = table.Column<int>(type: "integer", nullable: false),
                    record_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exercise_record_projections", x => new { x.workout_session_id, x.exercise_id });
                    table.ForeignKey(
                        name: "fk_exercise_record_projections_exercises_exercise_id",
                        column: x => x.exercise_id,
                        principalSchema: "workout_tracker",
                        principalTable: "exercises",
                        principalColumn: "exercise_id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_exercise_record_projections_workout_sessions_workout_sessio",
                        column: x => x.workout_session_id,
                        principalSchema: "workout_tracker",
                        principalTable: "workout_sessions",
                        principalColumn: "workout_session_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "record_fact_backfill_states",
                schema: "workout_tracker",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    is_complete = table.Column<bool>(type: "boolean", nullable: false),
                    last_completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_session_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_record_fact_backfill_states", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "workout_total_record_heads",
                schema: "workout_tracker",
                columns: table => new
                {
                    planned_workout_id = table.Column<Guid>(type: "uuid", nullable: false),
                    maximum_total_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    incomplete_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workout_total_record_heads", x => x.planned_workout_id);
                });

            migrationBuilder.CreateTable(
                name: "workout_total_record_projections",
                schema: "workout_tracker",
                columns: table => new
                {
                    workout_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    planned_workout_id = table.Column<Guid>(type: "uuid", nullable: true),
                    current_total_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    record_total_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    is_complete = table.Column<bool>(type: "boolean", nullable: false),
                    prior_maximum_total_weight = table.Column<decimal>(type: "numeric(28,8)", precision: 28, scale: 8, nullable: true),
                    prior_incomplete_count = table.Column<int>(type: "integer", nullable: false),
                    record_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_workout_total_record_projections", x => x.workout_session_id);
                    table.ForeignKey(
                        name: "fk_workout_total_record_projections_workout_sessions_workout_s",
                        column: x => x.workout_session_id,
                        principalSchema: "workout_tracker",
                        principalTable: "workout_sessions",
                        principalColumn: "workout_session_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                schema: "workout_tracker",
                table: "record_fact_backfill_states",
                columns: ["id", "is_complete"],
                values: [(short)1, false]);

            migrationBuilder.CreateIndex(
                name: "ix_exercise_record_projections_exercise_id_current_maximum_wei",
                schema: "workout_tracker",
                table: "exercise_record_projections",
                columns: ["exercise_id", "current_maximum_weight"]);

            migrationBuilder.CreateIndex(
                name: "ix_exercise_record_projections_exercise_id_has_malformed_weight",
                schema: "workout_tracker",
                table: "exercise_record_projections",
                columns: ["exercise_id", "has_malformed_weight"]);

            migrationBuilder.CreateIndex(
                name: "ix_workout_total_record_projections_planned_workout_id_current",
                schema: "workout_tracker",
                table: "workout_total_record_projections",
                columns: ["planned_workout_id", "current_total_weight"]);

            migrationBuilder.CreateIndex(
                name: "ix_workout_total_record_projections_planned_workout_id_is_comp",
                schema: "workout_tracker",
                table: "workout_total_record_projections",
                columns: ["planned_workout_id", "is_complete"]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "exercise_record_heads",
                schema: "workout_tracker");

            migrationBuilder.DropTable(
                name: "exercise_record_projections",
                schema: "workout_tracker");

            migrationBuilder.DropTable(
                name: "record_fact_backfill_states",
                schema: "workout_tracker");

            migrationBuilder.DropTable(
                name: "workout_total_record_heads",
                schema: "workout_tracker");

            migrationBuilder.DropTable(
                name: "workout_total_record_projections",
                schema: "workout_tracker");
        }
    }
}
