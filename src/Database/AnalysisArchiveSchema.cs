namespace Ruoyu.Study.Student.Database;

internal static class AnalysisArchiveSchema
{
    internal const string ExerciseHomework = """
        CREATE TABLE IF NOT EXISTS analysis_archive.exercise_homework (
            attachment_id uuid PRIMARY KEY REFERENCES analysis_archive.attachment(id) ON DELETE CASCADE,
            homework_id uuid NOT NULL UNIQUE,
            confirmed boolean NOT NULL DEFAULT false
        );
        """;

    internal const string Sql = """
        CREATE SCHEMA IF NOT EXISTS analysis_archive;
        CREATE TABLE IF NOT EXISTS analysis_archive.report (
            id uuid PRIMARY KEY,
            student_id uuid NOT NULL REFERENCES student_profile(id) ON DELETE CASCADE,
            subject integer NOT NULL CHECK (subject BETWEEN 1 AND 9),
            term text NOT NULL,
            analysis_date date NOT NULL,
            previous_report uuid,
            previous_revision integer,
            UNIQUE (id,student_id,subject)
        );
        CREATE INDEX IF NOT EXISTS ix_analysis_student_date
            ON analysis_archive.report(student_id,analysis_date DESC,id);
        CREATE TABLE IF NOT EXISTS analysis_archive.revision (
            report_id uuid NOT NULL,
            student_id uuid NOT NULL,
            subject integer NOT NULL,
            number integer NOT NULL CHECK (number > 0),
            request_id uuid NOT NULL,
            digest text NOT NULL,
            author text NOT NULL,
            saved_at timestamptz NOT NULL DEFAULT now(),
            reason text NOT NULL,
            body jsonb NOT NULL,
            PRIMARY KEY(report_id,number),
            FOREIGN KEY (report_id,student_id,subject)
                REFERENCES analysis_archive.report(id,student_id,subject) ON DELETE CASCADE,
            UNIQUE(student_id,request_id)
        );
        CREATE TABLE IF NOT EXISTS analysis_archive.attachment (
            id uuid PRIMARY KEY,
            report_id uuid NOT NULL,
            revision integer NOT NULL,
            name text NOT NULL,
            purpose text NOT NULL,
            audience text NOT NULL CHECK (audience IN ('student','teacher','private')),
            sha256 text NOT NULL,
            content bytea NOT NULL,
            FOREIGN KEY(report_id,revision)
                REFERENCES analysis_archive.revision(report_id,number) ON DELETE CASCADE,
            UNIQUE(report_id,revision,name)
        );
        """;
}
