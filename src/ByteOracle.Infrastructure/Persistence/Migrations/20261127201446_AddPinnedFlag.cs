using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ByteOracle.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261127201446_AddPinnedFlag : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsPinned",
            table: "objects",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IsPinned",
            table: "objects");
    }
}
