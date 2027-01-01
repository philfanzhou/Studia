using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Ruoyu.Study.Student.Database.Migrations;

[DbContext(typeof(StudentDbContext))]
[Migration("20270101010000_ImageIdentity")]
public sealed class ImageIdentity : Migration
{
    // Renaming preserves all existing foreign keys and holder identities. Object relocation is separate.
    internal const string Sql = """
        DO $identity$
        BEGIN
          IF to_regclass('public.image') IS NOT NULL THEN
            PERFORM upload_sha256,current_file_id FROM image LIMIT 0;
            RETURN;
          END IF;
          ALTER TABLE shared_original RENAME TO image;
          ALTER TABLE image RENAME COLUMN sha256 TO upload_sha256;
          ALTER TABLE image ADD COLUMN revision bigint NOT NULL DEFAULT 1 CHECK(revision>0),
            ADD COLUMN current_file_id uuid NOT NULL DEFAULT gen_random_uuid();
          CREATE TABLE image_file (
            file_id uuid PRIMARY KEY, image_id uuid NOT NULL REFERENCES image(image_id),
            object_key text NOT NULL UNIQUE, content_sha256 varchar(64) NOT NULL,
            mime_type text NOT NULL, byte_length integer NOT NULL CHECK(byte_length>0),
            width integer CHECK(width>0), height integer CHECK(height>0),
            variant text NOT NULL DEFAULT 'full' CHECK(variant IN ('full','thumbnail','small','medium')),
            source_file_id uuid, retired_at timestamptz,
            UNIQUE(image_id,file_id),
            CHECK((variant='full')=(source_file_id IS NULL)),
            FOREIGN KEY(image_id,source_file_id) REFERENCES image_file(image_id,file_id));
          CREATE INDEX image_retired ON image_file(retired_at) WHERE retired_at IS NOT NULL;
          CREATE UNIQUE INDEX image_variant_once ON image_file(source_file_id,variant) WHERE retired_at IS NULL;
          INSERT INTO image_file(file_id,image_id,object_key,content_sha256,mime_type,byte_length)
            SELECT current_file_id,image_id,object_key,upload_sha256,mime_type,byte_length FROM image;
          ALTER TABLE image DROP COLUMN object_key, DROP COLUMN mime_type, DROP COLUMN byte_length,
            ALTER COLUMN current_file_id DROP DEFAULT,
            ADD CONSTRAINT current_image_file FOREIGN KEY(image_id,current_file_id)
              REFERENCES image_file(image_id,file_id) DEFERRABLE INITIALLY DEFERRED;
          CREATE VIEW shared_original AS
            SELECT i.image_id,i.student_id,f.content_sha256 AS sha256,f.object_key,f.mime_type,f.byte_length,
              i.upload_sha256,i.revision,f.width,f.height
            FROM image i JOIN image_file f ON f.file_id=i.current_file_id;
          CREATE TABLE image_request (
            student_id text NOT NULL, request_id uuid NOT NULL, kind text NOT NULL, owner_id uuid NOT NULL,
            image_id uuid NOT NULL REFERENCES image(image_id), PRIMARY KEY(student_id,request_id));
          CREATE TABLE image_candidate (
            student_id text NOT NULL, digest text NOT NULL, file_id uuid NOT NULL UNIQUE DEFAULT gen_random_uuid(),
            extension text NOT NULL CHECK(extension IN ('.png','.jpg','.webp')),
            created_at timestamptz NOT NULL DEFAULT now(), PRIMARY KEY(student_id,digest));
        END $identity$;
        """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Sql);
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            LOCK TABLE image, image_candidate IN ACCESS EXCLUSIVE MODE;
            DO $$ BEGIN
              IF EXISTS(SELECT FROM image) OR EXISTS(SELECT FROM image_candidate) THEN
                RAISE EXCEPTION 'Restore the matching database and object backup together.';
              END IF;
            END $$;
            DROP VIEW shared_original;
            ALTER TABLE image DROP CONSTRAINT current_image_file;
            DROP TABLE image_candidate,image_request,image_file;
            ALTER TABLE image DROP COLUMN revision,DROP COLUMN current_file_id,
              ADD COLUMN object_key text NOT NULL UNIQUE, ADD COLUMN mime_type text NOT NULL,
              ADD COLUMN byte_length integer NOT NULL CHECK(byte_length>0);
            ALTER TABLE image RENAME COLUMN upload_sha256 TO sha256;
            ALTER TABLE image RENAME TO shared_original;
            """);
}
