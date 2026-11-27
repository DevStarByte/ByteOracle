using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ByteOracle.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261127220642_SearchIndex : Migration
{
    /// <inheritdoc />
    /// <remarks>
    /// Full-text index over all records. Maintained by the services in the same transaction as the
    /// record itself. unicode61 with remove_diacritics=2 folds accents, so "Koln" finds "Köln"
    /// (it does not map "ß" to "ss"); prefix indexes speed up type-ahead search.
    /// </remarks>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "CREATE VIRTUAL TABLE search_index USING fts5(" +
            "object_id UNINDEXED, kind UNINDEXED, ref_code, title, summary, body, tags, " +
            "tokenize = 'unicode61 remove_diacritics 2', prefix = '2 3');");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE IF EXISTS search_index;");
    }
}
