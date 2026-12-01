namespace Ruoyu.Study.Student.Database;

/// <summary>The two databases share an operation ID, never a distributed transaction.</summary>
internal static class LearningHandoffSchema
{
    internal const string Sql = """
        CREATE TABLE IF NOT EXISTS learning_destination (
          singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
          store_id uuid NOT NULL, generation uuid, enroll_new boolean NOT NULL DEFAULT false,
          pending_student uuid, pending_operation uuid, pending_remote boolean,
          CHECK ((pending_student IS NULL) = (pending_operation IS NULL)
             AND (pending_student IS NULL) = (pending_remote IS NULL))
        );
        CREATE TABLE IF NOT EXISTS learning_student_route (
          student_id uuid PRIMARY KEY REFERENCES student_profile(id) ON DELETE CASCADE,
          remote boolean NOT NULL, provision boolean NOT NULL DEFAULT false,
          frozen_digest text
        );
        CREATE TABLE IF NOT EXISTS learning_delete_outbox (student_id uuid PRIMARY KEY);
        CREATE OR REPLACE FUNCTION learning_profile_created() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
          IF EXISTS (SELECT FROM learning_destination WHERE enroll_new) THEN
            INSERT INTO learning_student_route(student_id,remote,provision) VALUES(NEW.id,true,true);
          END IF;
          RETURN NEW;
        END $body$;
        CREATE OR REPLACE FUNCTION learning_profile_deleting() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
          PERFORM pg_advisory_xact_lock_shared(72786553492055144);
          IF EXISTS (SELECT FROM learning_destination WHERE pending_student=OLD.id) THEN
            RAISE EXCEPTION 'Learning transfer in progress' USING ERRCODE='40001';
          END IF;
          IF EXISTS (SELECT FROM learning_student_route WHERE student_id=OLD.id) THEN
            INSERT INTO learning_delete_outbox VALUES (OLD.id) ON CONFLICT DO NOTHING;
          END IF;
          RETURN OLD;
        END $body$;
        CREATE OR REPLACE TRIGGER learning_profile_created AFTER INSERT ON student_profile
          FOR EACH ROW EXECUTE FUNCTION learning_profile_created();
        CREATE OR REPLACE TRIGGER learning_profile_deleting BEFORE DELETE ON student_profile
          FOR EACH ROW EXECUTE FUNCTION learning_profile_deleting();
        """;
}
