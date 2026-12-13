using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ProductHub.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDraftHistoryAndDocumentQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ContentDrafts_GenerationId",
                table: "ContentDrafts"
            );

            migrationBuilder.AddColumn<string>(
                name: "ProcessingStage",
                table: "KnowledgeDocuments",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "Queued"
            );

            migrationBuilder.AddColumn<string>(
                name: "Revisions",
                table: "ContentDrafts",
                type: "nvarchar(max)",
                nullable: false,
                defaultValueSql: "N'[]'"
            );

            migrationBuilder.AddColumn<Guid>(
                name: "SourceDraftId",
                table: "ContentDrafts",
                type: "uniqueidentifier",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "ContentDrafts",
                type: "int",
                nullable: false,
                defaultValue: 1
            );

            migrationBuilder.CreateTable(
                name: "DocumentIngestionJobs",
                columns: table => new
                {
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    Status = table.Column<string>(
                        type: "nvarchar(30)",
                        maxLength: 30,
                        nullable: false
                    ),
                    LeaseToken = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LeaseExpiresAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: true
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentIngestionJobs", x => x.DocumentId);
                    table.ForeignKey(
                        name: "FK_DocumentIngestionJobs_KnowledgeDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "KnowledgeDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_ContentDrafts_GenerationId",
                table: "ContentDrafts",
                column: "GenerationId"
            );

            migrationBuilder.CreateIndex(
                name: "IX_DocumentIngestionJobs_Status",
                table: "DocumentIngestionJobs",
                column: "Status"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DocumentIngestionJobs");

            migrationBuilder.DropIndex(
                name: "IX_ContentDrafts_GenerationId",
                table: "ContentDrafts"
            );

            migrationBuilder.DropColumn(name: "ProcessingStage", table: "KnowledgeDocuments");

            migrationBuilder.DropColumn(name: "Revisions", table: "ContentDrafts");

            migrationBuilder.DropColumn(name: "SourceDraftId", table: "ContentDrafts");

            migrationBuilder.DropColumn(name: "Version", table: "ContentDrafts");

            migrationBuilder.CreateIndex(
                name: "IX_ContentDrafts_GenerationId",
                table: "ContentDrafts",
                column: "GenerationId",
                unique: true
            );
        }
    }
}
