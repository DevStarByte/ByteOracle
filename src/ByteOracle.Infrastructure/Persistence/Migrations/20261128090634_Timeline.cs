using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ByteOracle.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128090634_Timeline : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "timeline_events",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                Notes = table.Column<string>(type: "TEXT", maxLength: 20000, nullable: false),
                Date = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                Time = table.Column<string>(type: "TEXT", maxLength: 5, nullable: true),
                IsApproximate = table.Column<bool>(type: "INTEGER", nullable: false),
                Place = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                PlaceId = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_timeline_events", x => x.Id);
                table.ForeignKey(
                    name: "FK_timeline_events_objects_PlaceId",
                    column: x => x.PlaceId,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "timeline_event_records",
            columns: table => new
            {
                EventId = table.Column<Guid>(type: "TEXT", nullable: false),
                RecordId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_timeline_event_records", x => new { x.EventId, x.RecordId });
                table.ForeignKey(
                    name: "FK_timeline_event_records_objects_RecordId",
                    column: x => x.RecordId,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_timeline_event_records_timeline_events_EventId",
                    column: x => x.EventId,
                    principalTable: "timeline_events",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_timeline_event_records_RecordId",
            table: "timeline_event_records",
            column: "RecordId");

        migrationBuilder.CreateIndex(
            name: "IX_timeline_events_Date",
            table: "timeline_events",
            column: "Date");

        migrationBuilder.CreateIndex(
            name: "IX_timeline_events_PlaceId",
            table: "timeline_events",
            column: "PlaceId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "timeline_event_records");

        migrationBuilder.DropTable(
            name: "timeline_events");
    }
}
