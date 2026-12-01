using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ruoyu.Study.Student.Database.Migrations
{
    /// <inheritdoc />
    public partial class FingerprintSetNullOnDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Drop the existing CASCADE foreign key, then re-add as SET NULL so that
            // deleting an upload record preserves the fingerprint (upload_record_id set to NULL).
            migrationBuilder.DropForeignKey(
                name: "FK_image_fingerprint_image_upload_record_upload_record_id",
                table: "image_fingerprint");

            // Allow upload_record_id to be NULL (orphan fingerprint after upload record deletion).
            migrationBuilder.AlterColumn<Guid>(
                name: "upload_record_id",
                table: "image_fingerprint",
                type: "uuid",
                nullable: true,
                oldType: "uuid",
                oldNullable: false);

            migrationBuilder.AddForeignKey(
                name: "FK_image_fingerprint_image_upload_record_upload_record_id",
                table: "image_fingerprint",
                column: "upload_record_id",
                principalTable: "image_upload_record",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_image_fingerprint_image_upload_record_upload_record_id",
                table: "image_fingerprint");

            migrationBuilder.AlterColumn<Guid>(
                name: "upload_record_id",
                table: "image_fingerprint",
                type: "uuid",
                nullable: false,
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_image_fingerprint_image_upload_record_upload_record_id",
                table: "image_fingerprint",
                column: "upload_record_id",
                principalTable: "image_upload_record",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
