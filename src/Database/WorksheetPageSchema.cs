namespace Ruoyu.Study.Student.Database;

internal static class WorksheetPageSchema
{
    internal const string Sql = """
        DO $$ BEGIN
          IF NOT EXISTS (SELECT FROM pg_constraint WHERE conrelid='student_exam'::regclass AND conname='student_exam_60_pages') THEN
            ALTER TABLE student_exam DROP CONSTRAINT IF EXISTS student_exam_page_count_check;
            ALTER TABLE student_exam ADD CONSTRAINT student_exam_60_pages CHECK (page_count BETWEEN 1 AND 60);
          END IF;
        END $$;
        ALTER TABLE original_hold ADD COLUMN IF NOT EXISTS worksheet_job boolean NOT NULL DEFAULT false;
        CREATE TABLE IF NOT EXISTS worksheet_page (
            image_id uuid PRIMARY KEY REFERENCES shared_original(image_id) ON DELETE CASCADE,
            width integer NOT NULL, height integer NOT NULL, orientation integer);
        """;
}
