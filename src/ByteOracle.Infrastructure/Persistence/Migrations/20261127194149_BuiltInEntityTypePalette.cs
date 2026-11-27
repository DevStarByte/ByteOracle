using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ByteOracle.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261127194149_BuiltInEntityTypePalette : Migration
{
    /// <inheritdoc />
    /// <remarks>Recolors built-in types to the validated categorical palette, leaving user-edited colors alone.</remarks>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#3987E5' WHERE Key = 'person' AND IsBuiltIn = 1 AND Color = '#5FA8D3';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#D95926' WHERE Key = 'organization' AND IsBuiltIn = 1 AND Color = '#8C7AE6';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#199E70' WHERE Key = 'company' AND IsBuiltIn = 1 AND Color = '#4FB8A8';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#C98500' WHERE Key = 'location' AND IsBuiltIn = 1 AND Color = '#D4A35F';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#D55181' WHERE Key = 'group' AND IsBuiltIn = 1 AND Color = '#C77A9B';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#0CA30C' WHERE Key = 'project' AND IsBuiltIn = 1 AND Color = '#7FA65A';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#5FA8D3' WHERE Key = 'person' AND IsBuiltIn = 1 AND Color = '#3987E5';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#8C7AE6' WHERE Key = 'organization' AND IsBuiltIn = 1 AND Color = '#D95926';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#4FB8A8' WHERE Key = 'company' AND IsBuiltIn = 1 AND Color = '#199E70';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#D4A35F' WHERE Key = 'location' AND IsBuiltIn = 1 AND Color = '#C98500';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#C77A9B' WHERE Key = 'group' AND IsBuiltIn = 1 AND Color = '#D55181';");
        migrationBuilder.Sql("UPDATE entity_types SET Color = '#7FA65A' WHERE Key = 'project' AND IsBuiltIn = 1 AND Color = '#0CA30C';");
    }
}
