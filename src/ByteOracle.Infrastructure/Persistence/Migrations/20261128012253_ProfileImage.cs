using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ByteOracle.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261128012253_ProfileImage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "ProfileImageId",
            table: "entities",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ProfileImageId",
            table: "entities");
    }
}
