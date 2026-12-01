namespace Ruoyu.Study.Student.Database;

/// <summary>Retired by <see cref="RetiredMistakeSourceSchema"/>; kept only for the historical migrations.</summary>
internal static class SourceHandoffSchema
{
    internal const string Sql = """
        LOCK TABLE image_upload_record,upload_source_snapshot IN ACCESS EXCLUSIVE MODE;
        CREATE TABLE IF NOT EXISTS source_handoff_receipt (
          receipt_id uuid PRIMARY KEY, snapshot_id uuid NOT NULL REFERENCES upload_source_snapshot(snapshot_id) ON DELETE RESTRICT,
          source_upload_id uuid NOT NULL, content_revision uuid NOT NULL, operation_id text NOT NULL,
          student_id text NOT NULL, groups_digest text NOT NULL, payload_canonical text NOT NULL,
          payload_digest text NOT NULL, targets text NOT NULL, target_keys text[] NOT NULL,
          committed_at timestamptz NOT NULL, record_deleted boolean NOT NULL,
          remaining_image_count integer NOT NULL, resulting_content_revision uuid,
          CONSTRAINT "IX_source_handoff_receipt_SnapshotId" UNIQUE(snapshot_id),
          CONSTRAINT "IX_source_handoff_receipt_SourceUploadId_ContentRevision" UNIQUE(source_upload_id,content_revision),
          CONSTRAINT "IX_source_handoff_receipt_OperationId" UNIQUE(operation_id)
        );
        DO $body$ BEGIN
          IF NOT EXISTS(SELECT 1 FROM pg_constraint WHERE conrelid='source_handoff_receipt'::regclass AND conname='source_handoff_receipt_snapshot_id_fkey') THEN
            ALTER TABLE source_handoff_receipt ADD CONSTRAINT source_handoff_receipt_snapshot_id_fkey FOREIGN KEY(snapshot_id) REFERENCES upload_source_snapshot(snapshot_id) ON DELETE RESTRICT;
          END IF;
        END $body$;
        DO $body$ DECLARE fk record; BEGIN
          FOR fk IN SELECT conname FROM pg_constraint WHERE conrelid='upload_source_snapshot'::regclass
            AND contype='f' AND confrelid='image_upload_record'::regclass LOOP
            EXECUTE format('ALTER TABLE upload_source_snapshot DROP CONSTRAINT %I',fk.conname);
          END LOOP;
        END $body$;
        CREATE OR REPLACE FUNCTION handoff_encode(VARIADIC values_in text[]) RETURNS text LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE b bytea:=''::bytea; v text; n integer; prefix bytea;
        BEGIN
          FOREACH v IN ARRAY values_in LOOP
            IF v IS NULL THEN RAISE EXCEPTION 'invalid_handoff_canonical'; END IF;
            n:=octet_length(convert_to(v,'UTF8')); prefix:=decode('00000000','hex');
            prefix:=set_byte(set_byte(set_byte(set_byte(prefix,0,n&255),1,(n>>8)&255),2,(n>>16)&255),3,(n>>24)&255);
            b:=b||prefix||convert_to(v,'UTF8');
          END LOOP;
          RETURN replace(encode(b,'base64'),chr(10),'');
        END $body$;
        CREATE OR REPLACE FUNCTION handoff_payload(input_source uuid,input_revision uuid,input_snapshot uuid,input_student text,input_groups text,input_targets text)
        RETURNS text LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE encoded text[];
        BEGIN
          SELECT array_agg(handoff_encode(t->>'sourcePath',t->>'targetKey',t->>'length',t->>'sha256') ORDER BY upload_revision_text(t->>'sourcePath') COLLATE "C")
            INTO encoded FROM jsonb_array_elements(input_targets::jsonb) t;
          RETURN handoff_encode('source-handoff-v1','mistake-handoff:'||input_snapshot::text,input_source::text,input_revision::text,
            input_snapshot::text,input_student,input_groups,handoff_encode(VARIADIC COALESCE(encoded,ARRAY[]::text[])));
        END $body$;
        CREATE OR REPLACE FUNCTION handoff_projection(input_paths text) RETURNS jsonb LANGUAGE sql IMMUTABLE AS $body$
          SELECT COALESCE(jsonb_agg(e ORDER BY ord),'[]'::jsonb) FROM jsonb_array_elements(upload_revision_paths(input_paths)) WITH ORDINALITY a(e,ord)
            WHERE e->>1<>upload_revision_text('mistake')
        $body$;
        CREATE OR REPLACE FUNCTION handoff_snapshot_paths(input_manifest text) RETURNS jsonb LANGUAGE sql IMMUTABLE AS $body$
          SELECT COALESCE(jsonb_agg(jsonb_build_array(e->>upload_revision_text('path'),e->>upload_revision_text('type')) ORDER BY ord),'[]'::jsonb)
          FROM jsonb_array_elements(upload_revision_json(input_manifest)::jsonb->upload_revision_text('images')) WITH ORDINALITY a(e,ord)
        $body$;
        CREATE OR REPLACE FUNCTION handoff_snapshot_projection(input_manifest text) RETURNS jsonb LANGUAGE sql IMMUTABLE AS $body$
          SELECT COALESCE(jsonb_agg(e ORDER BY ord),'[]'::jsonb) FROM jsonb_array_elements(handoff_snapshot_paths(input_manifest)) WITH ORDINALITY a(e,ord)
          WHERE e->>1<>upload_revision_text('mistake')
        $body$;
        CREATE OR REPLACE FUNCTION guard_source_handoff_receipt() RETURNS trigger LANGUAGE plpgsql AS $body$
        DECLARE s upload_source_snapshot; r image_upload_record; manifest jsonb; candidate jsonb; expected jsonb; canonical text; keys text[];
        BEGIN
          IF TG_OP='DELETE' OR TG_OP='TRUNCATE' THEN RAISE EXCEPTION 'handoff_immutable' USING ERRCODE='P0001'; END IF;
          IF TG_OP='UPDATE' THEN
            IF OLD.resulting_content_revision IS NOT NULL
              OR OLD.record_deleted OR NEW.resulting_content_revision IS NULL
              OR (to_jsonb(NEW)-'resulting_content_revision') IS DISTINCT FROM (to_jsonb(OLD)-'resulting_content_revision') THEN
              RAISE EXCEPTION 'handoff_immutable' USING ERRCODE='P0001';
            END IF;
            RETURN NEW;
          END IF;
          SELECT * INTO STRICT s FROM upload_source_snapshot WHERE snapshot_id=NEW.snapshot_id;
          SELECT * INTO STRICT r FROM image_upload_record WHERE id=s.source_upload_id FOR UPDATE;
          manifest:=upload_revision_json(s.manifest)::jsonb;
          IF (NEW.source_upload_id,NEW.content_revision,NEW.student_id) IS DISTINCT FROM (s.source_upload_id,s.content_revision,NEW.student_id)
             OR upload_revision_text(NEW.student_id)<>manifest->>upload_revision_text('studentId')
             OR r.content_revision<>s.content_revision OR r.student_id<>NEW.student_id
             OR upload_revision_paths(r.image_paths)<>handoff_snapshot_paths(s.manifest)
             OR upload_revision_rotations(r.image_rotations)<>manifest->upload_revision_text('imageRotations')
             OR NEW.receipt_id='00000000-0000-0000-0000-000000000000'
             OR NEW.operation_id<>'mistake-handoff:'||s.snapshot_id::text OR NEW.groups_digest !~ '^[0-9a-f]{64}$'
             OR NEW.committed_at<'1970-01-01' OR NEW.remaining_image_count<>jsonb_array_length(handoff_projection(r.image_paths))
             OR NEW.record_deleted<>(NEW.remaining_image_count=0) OR NEW.resulting_content_revision IS NOT NULL THEN
            RAISE EXCEPTION 'handoff_binding' USING ERRCODE='P0001';
          END IF;
          expected:=(SELECT jsonb_agg(e ORDER BY e->>upload_revision_text('path') COLLATE "C") FROM
             (SELECT DISTINCT e FROM jsonb_array_elements(manifest->upload_revision_text('images')) e WHERE e->>upload_revision_text('type')=upload_revision_text('mistake')) a);
          IF jsonb_typeof(NEW.targets::jsonb)<>'array' OR jsonb_array_length(NEW.targets::jsonb)<>jsonb_array_length(expected)
             OR jsonb_array_length(expected)=0 THEN RAISE EXCEPTION 'handoff_targets' USING ERRCODE='P0001'; END IF;
          FOR candidate IN SELECT value FROM jsonb_array_elements(NEW.targets::jsonb) LOOP
            IF NOT EXISTS(SELECT 1 FROM jsonb_array_elements(expected) e WHERE e->>upload_revision_text('path')=upload_revision_text(candidate->>'sourcePath')
                AND e->>upload_revision_text('length')=candidate->>'length' AND e->>upload_revision_text('sha256')=upload_revision_text(candidate->>'sha256'))
              OR candidate->>'targetKey' !~ ('^mistakes/source-targets/'||s.source_upload_id::text||'/'||s.content_revision::text||'/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/original$')
              OR split_part(candidate->>'targetKey','/',5)='00000000-0000-0000-0000-000000000000'
              OR (candidate->>'length') !~ '^(0|[1-9][0-9]*)$' OR candidate->>'sha256' !~ '^[0-9a-f]{64}$' THEN
              RAISE EXCEPTION 'handoff_targets' USING ERRCODE='P0001'; END IF;
          END LOOP;
          IF (SELECT count(DISTINCT t->>'sourcePath') FROM jsonb_array_elements(NEW.targets::jsonb) t)<>jsonb_array_length(expected) THEN
            RAISE EXCEPTION 'handoff_targets' USING ERRCODE='P0001'; END IF;
          SELECT array_agg(t->>'targetKey' ORDER BY upload_revision_text(t->>'sourcePath') COLLATE "C") INTO keys FROM jsonb_array_elements(NEW.targets::jsonb) t;
          canonical:=handoff_payload(NEW.source_upload_id,NEW.content_revision,NEW.snapshot_id,NEW.student_id,NEW.groups_digest,NEW.targets);
          IF NEW.target_keys<>keys OR NEW.payload_canonical<>canonical OR NEW.payload_digest<>encode(sha256(convert_to(canonical,'UTF8')),'hex') THEN
            RAISE EXCEPTION 'handoff_binding' USING ERRCODE='P0001'; END IF;
          RETURN NEW;
        END $body$;
        DROP TRIGGER IF EXISTS trg_source_handoff_receipt ON source_handoff_receipt;
        CREATE TRIGGER trg_source_handoff_receipt BEFORE INSERT OR UPDATE OR DELETE ON source_handoff_receipt FOR EACH ROW EXECUTE FUNCTION guard_source_handoff_receipt();
        DROP TRIGGER IF EXISTS trg_handoff_receipt_truncate ON source_handoff_receipt;
        CREATE TRIGGER trg_handoff_receipt_truncate BEFORE TRUNCATE ON source_handoff_receipt FOR EACH STATEMENT EXECUTE FUNCTION guard_source_handoff_receipt();
        CREATE OR REPLACE FUNCTION guard_handoff_receipt_result() RETURNS trigger LANGUAGE plpgsql AS $body$
        DECLARE receipt source_handoff_receipt; s upload_source_snapshot; r image_upload_record;
        BEGIN
          SELECT * INTO STRICT receipt FROM source_handoff_receipt WHERE receipt_id=NEW.receipt_id;
          SELECT * INTO STRICT s FROM upload_source_snapshot WHERE snapshot_id=receipt.snapshot_id;
          IF receipt.record_deleted THEN
            IF EXISTS(SELECT 1 FROM image_upload_record WHERE id=receipt.source_upload_id)
              OR NOT EXISTS(SELECT 1 FROM upload_record_removal_tombstone WHERE record_id=receipt.source_upload_id
                AND removed_image_count=jsonb_array_length(upload_revision_json(s.manifest)::jsonb->upload_revision_text('images'))) THEN
              RAISE EXCEPTION 'handoff_result_binding' USING ERRCODE='P0001'; END IF;
          ELSE
            SELECT * INTO STRICT r FROM image_upload_record WHERE id=receipt.source_upload_id;
            IF receipt.resulting_content_revision IS NULL OR r.content_revision<>receipt.resulting_content_revision OR r.content_revision=s.content_revision
              OR r.student_id<>receipt.student_id OR upload_revision_paths(r.image_paths)<>handoff_snapshot_projection(s.manifest)
              OR upload_revision_rotations(r.image_rotations)<>upload_revision_json(s.manifest)::jsonb->upload_revision_text('imageRotations') THEN
              RAISE EXCEPTION 'handoff_result_binding' USING ERRCODE='P0001'; END IF;
          END IF;
          RETURN NULL;
        END $body$;
        DROP TRIGGER IF EXISTS trg_handoff_receipt_result ON source_handoff_receipt;
        CREATE CONSTRAINT TRIGGER trg_handoff_receipt_result AFTER INSERT OR UPDATE ON source_handoff_receipt DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION guard_handoff_receipt_result();
        CREATE OR REPLACE FUNCTION guard_active_source_truncate() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
          IF EXISTS(SELECT 1 FROM upload_source_snapshot s WHERE NOT EXISTS(SELECT 1 FROM source_handoff_receipt h WHERE h.snapshot_id=s.snapshot_id)) THEN
            RAISE EXCEPTION 'source_frozen' USING ERRCODE='P0001'; END IF;
          RETURN NULL;
        END $body$;
        DROP TRIGGER IF EXISTS trg_active_source_truncate ON image_upload_record;
        CREATE TRIGGER trg_active_source_truncate BEFORE TRUNCATE ON image_upload_record FOR EACH STATEMENT EXECUTE FUNCTION guard_active_source_truncate();
        CREATE OR REPLACE FUNCTION guard_acquired_upload_source() RETURNS trigger LANGUAGE plpgsql AS $body$
        DECLARE s upload_source_snapshot; h source_handoff_receipt;
        BEGIN
          IF TG_OP='INSERT' THEN
            IF EXISTS(SELECT 1 FROM upload_source_snapshot WHERE source_upload_id=NEW.id)
              OR EXISTS(SELECT 1 FROM upload_record_removal_tombstone WHERE record_id=NEW.id)
              OR EXISTS(SELECT 1 FROM source_handoff_receipt WHERE source_upload_id=NEW.id AND record_deleted) THEN
              RAISE EXCEPTION 'source_retired' USING ERRCODE='P0001'; END IF;
            RETURN NEW;
          END IF;
          IF EXISTS(SELECT 1 FROM upload_source_snapshot WHERE source_upload_id=OLD.id AND upload_revision_json(manifest)::jsonb->>upload_revision_text('studentId')<>upload_revision_text(CASE WHEN TG_OP='DELETE' THEN OLD.student_id ELSE NEW.student_id END)) THEN
            RAISE EXCEPTION 'source_owner_immutable' USING ERRCODE='P0001'; END IF;
          FOR s IN SELECT * FROM upload_source_snapshot WHERE source_upload_id=OLD.id LOOP
            SELECT * INTO h FROM source_handoff_receipt WHERE snapshot_id=s.snapshot_id;
            IF NOT FOUND THEN
              IF TG_OP='DELETE' THEN RAISE EXCEPTION 'source_frozen' USING ERRCODE='P0001'; END IF;
              IF (NEW.student_id,upload_revision_paths(NEW.image_paths),upload_revision_rotations(NEW.image_rotations))
                 IS DISTINCT FROM (OLD.student_id,upload_revision_paths(OLD.image_paths),upload_revision_rotations(OLD.image_rotations)) THEN
                RAISE EXCEPTION 'source_frozen' USING ERRCODE='P0001'; END IF;
            ELSIF h.resulting_content_revision IS NULL THEN
              IF h.record_deleted THEN
                IF TG_OP<>'DELETE' THEN RAISE EXCEPTION 'handoff_result_binding' USING ERRCODE='P0001'; END IF;
              ELSE
                IF TG_OP='DELETE' THEN RAISE EXCEPTION 'handoff_result_binding' USING ERRCODE='P0001'; END IF;
                IF upload_revision_paths(NEW.image_paths)<>handoff_snapshot_projection(s.manifest)
                  OR upload_revision_rotations(NEW.image_rotations)<>upload_revision_json(s.manifest)::jsonb->upload_revision_text('imageRotations')
                  OR (NEW.status,NEW.comments,NEW.created_at) IS DISTINCT FROM (OLD.status,OLD.comments,OLD.created_at) THEN
                  RAISE EXCEPTION 'handoff_result_binding' USING ERRCODE='P0001'; END IF;
              END IF;
            END IF;
          END LOOP;
          IF TG_OP='DELETE' THEN RETURN OLD; END IF;
          RETURN NEW;
        END $body$;
        DROP TRIGGER IF EXISTS trg_acquired_upload_source ON image_upload_record;
        CREATE TRIGGER trg_acquired_upload_source BEFORE INSERT OR UPDATE OR DELETE ON image_upload_record FOR EACH ROW EXECUTE FUNCTION guard_acquired_upload_source();
        """;
    internal const string Down = """
        LOCK TABLE source_handoff_receipt,image_upload_record IN ACCESS EXCLUSIVE MODE;
        DO $body$ BEGIN IF EXISTS(SELECT 1 FROM source_handoff_receipt) THEN
          RAISE EXCEPTION 'Source handoff history prohibits schema downgrade'; END IF; END $body$;
        DROP TRIGGER trg_acquired_upload_source ON image_upload_record;
        DROP TRIGGER trg_active_source_truncate ON image_upload_record;
        DROP FUNCTION guard_active_source_truncate();
        DROP TABLE source_handoff_receipt;
        ALTER TABLE upload_source_snapshot ADD CONSTRAINT upload_source_snapshot_source_upload_id_fkey FOREIGN KEY(source_upload_id) REFERENCES image_upload_record(id) ON DELETE RESTRICT;
        DROP FUNCTION guard_source_handoff_receipt(),guard_handoff_receipt_result(),handoff_snapshot_projection(text),handoff_snapshot_paths(text),handoff_projection(text),handoff_payload(uuid,uuid,uuid,text,text,text),handoff_encode(text[]);
        """;
}
