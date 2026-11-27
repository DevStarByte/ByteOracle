using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ByteOracle.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261127191737_InitialSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "activity_log",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                OccurredAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                Action = table.Column<int>(type: "INTEGER", nullable: false),
                ObjectId = table.Column<Guid>(type: "TEXT", nullable: true),
                ObjectTitle = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                DetailsJson = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_activity_log", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "categories",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                ParentId = table.Column<Guid>(type: "TEXT", nullable: true),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_categories", x => x.Id);
                table.ForeignKey(
                    name: "FK_categories_categories_ParentId",
                    column: x => x.ParentId,
                    principalTable: "categories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "entity_types",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Label = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Icon = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Color = table.Column<string>(type: "TEXT", maxLength: 9, nullable: false),
                IsBuiltIn = table.Column<bool>(type: "INTEGER", nullable: false),
                FieldSchemaJson = table.Column<string>(type: "TEXT", nullable: false),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_entity_types", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "objects",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                RefCode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Title = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                Summary = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                Sensitivity = table.Column<int>(type: "INTEGER", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                ArchivedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_objects", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ref_counters",
            columns: table => new
            {
                Prefix = table.Column<string>(type: "TEXT", maxLength: 8, nullable: false),
                Year = table.Column<int>(type: "INTEGER", nullable: false),
                Next = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ref_counters", x => new { x.Prefix, x.Year });
            });

        migrationBuilder.CreateTable(
            name: "relationship_types",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Label = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                InverseLabel = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                IsDirected = table.Column<bool>(type: "INTEGER", nullable: false),
                Color = table.Column<string>(type: "TEXT", maxLength: 9, nullable: false),
                IsBuiltIn = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_relationship_types", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "settings",
            columns: table => new
            {
                Key = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                ValueJson = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_settings", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "tags",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                NormalizedName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Color = table.Column<string>(type: "TEXT", maxLength: 9, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_tags", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "dossiers",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Status = table.Column<int>(type: "INTEGER", nullable: false),
                CategoryId = table.Column<Guid>(type: "TEXT", nullable: true),
                ContentJson = table.Column<string>(type: "TEXT", nullable: false),
                ContentText = table.Column<string>(type: "TEXT", nullable: false),
                MetadataJson = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_dossiers", x => x.Id);
                table.ForeignKey(
                    name: "FK_dossiers_categories_CategoryId",
                    column: x => x.CategoryId,
                    principalTable: "categories",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "FK_dossiers_objects_Id",
                    column: x => x.Id,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "entities",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                EntityTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                FieldsJson = table.Column<string>(type: "TEXT", nullable: false),
                ContentJson = table.Column<string>(type: "TEXT", nullable: false),
                ContentText = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_entities", x => x.Id);
                table.ForeignKey(
                    name: "FK_entities_entity_types_EntityTypeId",
                    column: x => x.EntityTypeId,
                    principalTable: "entity_types",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_entities_objects_Id",
                    column: x => x.Id,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "files",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OriginalName = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                MediaType = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                SizeBytes = table.Column<long>(type: "INTEGER", nullable: false),
                Sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                BlobId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                ExtractedText = table.Column<string>(type: "TEXT", nullable: false),
                ThumbnailBlobId = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_files", x => x.Id);
                table.ForeignKey(
                    name: "FK_files_objects_Id",
                    column: x => x.Id,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "relationships",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                SourceId = table.Column<Guid>(type: "TEXT", nullable: false),
                TargetId = table.Column<Guid>(type: "TEXT", nullable: false),
                TypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                Note = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                Confidence = table.Column<int>(type: "INTEGER", nullable: false),
                ValidFrom = table.Column<DateOnly>(type: "TEXT", nullable: true),
                ValidTo = table.Column<DateOnly>(type: "TEXT", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_relationships", x => x.Id);
                table.ForeignKey(
                    name: "FK_relationships_objects_SourceId",
                    column: x => x.SourceId,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_relationships_objects_TargetId",
                    column: x => x.TargetId,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_relationships_relationship_types_TypeId",
                    column: x => x.TypeId,
                    principalTable: "relationship_types",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "object_tags",
            columns: table => new
            {
                object_id = table.Column<Guid>(type: "TEXT", nullable: false),
                tag_id = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_object_tags", x => new { x.object_id, x.tag_id });
                table.ForeignKey(
                    name: "FK_object_tags_objects_object_id",
                    column: x => x.object_id,
                    principalTable: "objects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_object_tags_tags_tag_id",
                    column: x => x.tag_id,
                    principalTable: "tags",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_activity_log_ObjectId",
            table: "activity_log",
            column: "ObjectId");

        migrationBuilder.CreateIndex(
            name: "IX_activity_log_OccurredAtUtc",
            table: "activity_log",
            column: "OccurredAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_categories_ParentId",
            table: "categories",
            column: "ParentId");

        migrationBuilder.CreateIndex(
            name: "IX_dossiers_CategoryId",
            table: "dossiers",
            column: "CategoryId");

        migrationBuilder.CreateIndex(
            name: "IX_dossiers_Status",
            table: "dossiers",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_entities_EntityTypeId",
            table: "entities",
            column: "EntityTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_entity_types_Key",
            table: "entity_types",
            column: "Key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_files_Sha256",
            table: "files",
            column: "Sha256");

        migrationBuilder.CreateIndex(
            name: "IX_object_tags_tag_id",
            table: "object_tags",
            column: "tag_id");

        migrationBuilder.CreateIndex(
            name: "IX_objects_CreatedAtUtc",
            table: "objects",
            column: "CreatedAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_objects_RefCode",
            table: "objects",
            column: "RefCode",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_objects_UpdatedAtUtc",
            table: "objects",
            column: "UpdatedAtUtc");

        migrationBuilder.CreateIndex(
            name: "IX_relationship_types_Key",
            table: "relationship_types",
            column: "Key",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_relationships_SourceId",
            table: "relationships",
            column: "SourceId");

        migrationBuilder.CreateIndex(
            name: "IX_relationships_TargetId",
            table: "relationships",
            column: "TargetId");

        migrationBuilder.CreateIndex(
            name: "IX_relationships_TypeId",
            table: "relationships",
            column: "TypeId");

        migrationBuilder.CreateIndex(
            name: "IX_tags_NormalizedName",
            table: "tags",
            column: "NormalizedName",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "activity_log");

        migrationBuilder.DropTable(
            name: "dossiers");

        migrationBuilder.DropTable(
            name: "entities");

        migrationBuilder.DropTable(
            name: "files");

        migrationBuilder.DropTable(
            name: "object_tags");

        migrationBuilder.DropTable(
            name: "ref_counters");

        migrationBuilder.DropTable(
            name: "relationships");

        migrationBuilder.DropTable(
            name: "settings");

        migrationBuilder.DropTable(
            name: "categories");

        migrationBuilder.DropTable(
            name: "entity_types");

        migrationBuilder.DropTable(
            name: "tags");

        migrationBuilder.DropTable(
            name: "objects");

        migrationBuilder.DropTable(
            name: "relationship_types");
    }
}
