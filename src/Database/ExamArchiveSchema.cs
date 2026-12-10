namespace Ruoyu.Study.Student.Database;

internal static class ExamArchiveSchema
{
    internal const string Sql = """
        CREATE TABLE IF NOT EXISTS student_exam (
          student_id uuid NOT NULL REFERENCES student_profile(id) ON DELETE CASCADE,
          id uuid NOT NULL, title text NOT NULL, subject integer NOT NULL, exam_date date NOT NULL,
          score numeric, max_score numeric, admission_hash text NOT NULL, analysis_job uuid,
          result_version integer, result_total integer, result_incorrect integer, result_uncertain integer,
          page_count integer NOT NULL CHECK (page_count BETWEEN 1 AND 30),
          PRIMARY KEY(student_id, id),
          CHECK ((score IS NULL AND max_score IS NULL) OR
            (score IS NOT NULL AND max_score IS NOT NULL AND max_score > 0 AND score BETWEEN 0 AND max_score)));
        CREATE INDEX IF NOT EXISTS student_exam_date_idx ON student_exam(student_id, exam_date DESC, id);
        CREATE TABLE IF NOT EXISTS student_exam_page (
          student_id uuid NOT NULL, exam_id uuid NOT NULL, position integer NOT NULL,
          image_id uuid NOT NULL REFERENCES shared_original(image_id),
          PRIMARY KEY(student_id, exam_id, position),
          FOREIGN KEY(student_id, exam_id) REFERENCES student_exam(student_id, id) ON DELETE CASCADE);
        """;
}
