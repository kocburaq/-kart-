using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Isg.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Workflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "activated_at",
                table: "permits",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "close_first_by_id",
                table: "permits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "close_first_role",
                table: "permits",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "closed_at",
                table: "permits",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "cycle",
                table: "permits",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "original_end_time",
                table: "permits",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "pending_extension_by_id",
                table: "permits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "pending_extension_end",
                table: "permits",
                type: "time without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pending_extension_reason",
                table: "permits",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reject_reason",
                table: "permits",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "restart_correction",
                table: "permits",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "restart_first_by_id",
                table: "permits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "restart_first_role",
                table: "permits",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "return_reason",
                table: "permits",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "state_version",
                table: "permits",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "stop_reason",
                table: "permits",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "stopped_at",
                table: "permits",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "stopped_by_alarm",
                table: "permits",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "stopped_by_id",
                table: "permits",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "stopped_role",
                table: "permits",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "emergency_alarms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ended_by_id = table.Column<Guid>(type: "uuid", nullable: true),
                    end_note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_emergency_alarms", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "permit_approvals",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    permit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    cycle = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    comment = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    signature_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    data = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_approvals", x => x.id);
                    table.ForeignKey(
                        name: "fk_permit_approvals_permits_permit_id",
                        column: x => x.permit_id,
                        principalTable: "permits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_permit_approvals_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "permit_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    permit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    role = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    signature_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    data = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_permit_events_permits_permit_id",
                        column: x => x.permit_id,
                        principalTable: "permits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "permit_files",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    permit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    content_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    uploaded_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_permit_files", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_permits_status",
                table: "permits",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_emergency_alarms_ended_at",
                table: "emergency_alarms",
                column: "ended_at",
                unique: true,
                filter: "ended_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_permit_approvals_permit_id_cycle_kind_user_id",
                table: "permit_approvals",
                columns: new[] { "permit_id", "cycle", "kind", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_permit_approvals_user_id",
                table: "permit_approvals",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_permit_events_permit_id_at",
                table: "permit_events",
                columns: new[] { "permit_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_permit_files_permit_id_sha256",
                table: "permit_files",
                columns: new[] { "permit_id", "sha256" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "emergency_alarms");

            migrationBuilder.DropTable(
                name: "permit_approvals");

            migrationBuilder.DropTable(
                name: "permit_events");

            migrationBuilder.DropTable(
                name: "permit_files");

            migrationBuilder.DropIndex(
                name: "ix_permits_status",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "activated_at",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "close_first_by_id",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "close_first_role",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "closed_at",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "cycle",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "original_end_time",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "pending_extension_by_id",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "pending_extension_end",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "pending_extension_reason",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "reject_reason",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "restart_correction",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "restart_first_by_id",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "restart_first_role",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "return_reason",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "state_version",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "stop_reason",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "stopped_at",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "stopped_by_alarm",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "stopped_by_id",
                table: "permits");

            migrationBuilder.DropColumn(
                name: "stopped_role",
                table: "permits");
        }
    }
}
