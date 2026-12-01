namespace Ruoyu.Study.Student.Database;

/// <summary>Shared atomic schema convergence for migrations and stamped legacy databases.</summary>
internal static class UploadContentRevisionSchema
{
    internal const string Sql = """
        LOCK TABLE image_upload_record IN ACCESS EXCLUSIVE MODE;
        CREATE OR REPLACE FUNCTION upload_revision_blank(v text) RETURNS boolean
        LANGUAGE sql IMMUTABLE AS $body$
          SELECT v IS NULL OR btrim(v, chr(9)||chr(10)||chr(11)||chr(12)||chr(13)||chr(32)||chr(133)||chr(160)||chr(5760)||chr(8192)||chr(8193)||chr(8194)||chr(8195)||chr(8196)||chr(8197)||chr(8198)||chr(8199)||chr(8200)||chr(8201)||chr(8202)||chr(8232)||chr(8233)||chr(8239)||chr(8287)||chr(12288)) = ''
        $body$;
        CREATE OR REPLACE FUNCTION upload_revision_text(v text) RETURNS text
        LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE result text := ''; n integer; i integer;
        BEGIN
          FOR i IN 1..length(v) LOOP
            n := ascii(substr(v,i,1));
            IF n > 65535 THEN
              result := result || lpad(to_hex(55296 + ((n-65536)/1024)),4,'0') || lpad(to_hex(56320 + ((n-65536)%1024)),4,'0');
            ELSE result := result || lpad(to_hex(n),4,'0'); END IF;
          END LOOP;
          RETURN result;
        END $body$;
        CREATE OR REPLACE FUNCTION upload_revision_string(v json) RETURNS text
        LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE raw text := btrim(v::text,chr(9)||chr(10)||chr(13)||chr(32)); result text := ''; i integer := 2; c text; h text; n integer; low integer;
        BEGIN
          WHILE i < length(raw) LOOP
            c := substr(raw,i,1);
            IF c <> chr(92) THEN result := result || upload_revision_text(c);
            ELSE
              i := i + 1; c := substr(raw,i,1);
              IF c='u' THEN
                h := lower(substr(raw,i+1,4)); n := get_byte(decode(h,'hex'),0)*256+get_byte(decode(h,'hex'),1); i:=i+4;
                result := result || h;
              ELSE
                result := result || CASE c WHEN 'n' THEN '000a' WHEN 'r' THEN '000d' WHEN 't' THEN '0009' WHEN 'b' THEN '0008' WHEN 'f' THEN '000c' ELSE upload_revision_text(c) END;
              END IF;
            END IF;
            i := i + 1;
          END LOOP;
          RETURN result;
        END $body$;
        CREATE OR REPLACE FUNCTION upload_revision_valid_string(v text) RETURNS text
        LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE i integer:=1; n integer; low integer;
        BEGIN
          WHILE i <= length(v) LOOP
            n:=get_byte(decode(substr(v,i,4),'hex'),0)*256+get_byte(decode(substr(v,i,4),'hex'),1);
            IF n BETWEEN 55296 AND 56319 THEN
              IF i+4>length(v) THEN RAISE EXCEPTION 'Invalid surrogate pair'; END IF;
              low:=get_byte(decode(substr(v,i+4,4),'hex'),0)*256+get_byte(decode(substr(v,i+4,4),'hex'),1);
              IF low NOT BETWEEN 56320 AND 57343 THEN RAISE EXCEPTION 'Invalid surrogate pair'; END IF;
              i:=i+4;
            ELSIF n BETWEEN 56320 AND 57343 THEN RAISE EXCEPTION 'Invalid surrogate pair'; END IF;
            i:=i+4;
          END LOOP;
          RETURN v;
        END $body$;
        CREATE OR REPLACE FUNCTION upload_revision_encoded_blank(v text) RETURNS boolean
        LANGUAGE sql IMMUTABLE AS $body$
          SELECT v IS NULL OR v ~ '^(0009|000a|000b|000c|000d|0020|0085|00a0|1680|2000|2001|2002|2003|2004|2005|2006|2007|2008|2009|200a|2028|2029|202f|205f|3000)*$'
        $body$;
        CREATE OR REPLACE FUNCTION upload_revision_json(v text) RETURNS json
        LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE j json; depth integer:=0; i integer:=1; quoted boolean:=false; c text; start_at integer; encoded text:='';
        BEGIN
          BEGIN j := v::json; EXCEPTION WHEN invalid_text_representation THEN RETURN NULL; END;
          -- Match JsonDocument's default maximum depth without decoding unused object keys.
          WHILE i <= length(v) LOOP
            c:=substr(v,i,1);
            IF quoted THEN
              IF c=chr(92) THEN i:=i+1; ELSIF c='"' THEN
                quoted:=false; encoded:=encoded || to_json(upload_revision_string(substr(v,start_at,i-start_at+1)::json))::text;
              END IF;
            ELSIF c='"' THEN quoted:=true; start_at:=i;
            ELSIF c IN ('[','{') THEN depth:=depth+1; IF depth>64 THEN RETURN NULL; END IF; encoded:=encoded||c;
            ELSIF c IN (']','}') THEN depth:=depth-1; encoded:=encoded||c;
            ELSE encoded:=encoded||c; END IF;
            i:=i+1;
          END LOOP;
          RETURN encoded::json;
        END $body$;
        CREATE OR REPLACE FUNCTION upload_revision_paths(v text) RETURNS jsonb
        LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE j json; e json; p text; t text; result jsonb := '[]';
        BEGIN
          IF upload_revision_blank(v) THEN RETURN result; END IF;
          j := upload_revision_json(v);
          IF j IS NULL THEN RETURN jsonb_build_array(jsonb_build_array(upload_revision_text(v),upload_revision_text('mistake'))); END IF;
          IF json_typeof(j)='string' THEN
            p := upload_revision_valid_string(j#>>'{}');
            IF NOT upload_revision_encoded_blank(p) THEN RETURN jsonb_build_array(jsonb_build_array(p,upload_revision_text('mistake'))); END IF;
            RETURN result;
          END IF;
          IF json_typeof(j)<>'array' THEN RETURN jsonb_build_array(jsonb_build_array(upload_revision_text(v),upload_revision_text('mistake'))); END IF;
          FOR e IN SELECT value FROM json_array_elements(j) LOOP
            p := NULL; t := upload_revision_text('mistake');
            IF json_typeof(e)='object' THEN
              IF json_typeof(e->upload_revision_text('path'))='string' THEN p := upload_revision_valid_string(e->>upload_revision_text('path')); END IF;
              IF json_typeof(e->upload_revision_text('type'))='string' THEN t := upload_revision_valid_string(e->>upload_revision_text('type')); END IF;
            ELSIF json_typeof(e)='string' THEN p := upload_revision_valid_string(e#>>'{}'); END IF;
            IF NOT upload_revision_encoded_blank(p) THEN result := result || jsonb_build_array(jsonb_build_array(p,t)); END IF;
          END LOOP;
          RETURN result;
        END $body$;
        CREATE OR REPLACE FUNCTION upload_revision_rotations(v text) RETURNS jsonb
        LANGUAGE plpgsql IMMUTABLE AS $body$
        DECLARE j json; e json; n integer; result jsonb := '[]';
        BEGIN
          IF upload_revision_blank(v) THEN RETURN result; END IF;
          j := upload_revision_json(v);
          IF j IS NULL OR json_typeof(j)<>'array' THEN RETURN result; END IF;
          FOR e IN SELECT value FROM json_array_elements(j) LOOP
            IF json_typeof(e)='number' THEN
              -- JsonElement.GetInt32 rejects fractional/exponent lexical forms, even 1.0.
              IF e::text !~ '^-?[0-9]+$' THEN RAISE EXCEPTION 'Invalid Int32 rotation'; END IF;
              n := e::text::integer;
              result := result || jsonb_build_array(n);
            END IF;
          END LOOP;
          RETURN result;
        END $body$;
        DO $body$
        DECLARE r record; invalid_ids text := ''; reason text;
        BEGIN
          FOR r IN SELECT id,image_paths,image_rotations FROM image_upload_record ORDER BY id LOOP
            BEGIN
              PERFORM upload_revision_paths(r.image_paths), upload_revision_rotations(r.image_rotations);
            EXCEPTION WHEN OTHERS THEN
              GET STACKED DIAGNOSTICS reason = MESSAGE_TEXT;
              invalid_ids := invalid_ids || r.id::text || ': ' || reason || '; ';
            END;
          END LOOP;
          IF invalid_ids<>'' THEN RAISE EXCEPTION 'Content revision preflight rejected records: %', invalid_ids; END IF;
        END $body$;
        ALTER TABLE image_upload_record ADD COLUMN IF NOT EXISTS content_revision uuid;
        -- Existing populated revisions survive startup convergence and migration replay.
        UPDATE image_upload_record SET content_revision=gen_random_uuid()
          WHERE content_revision IS NULL OR content_revision='00000000-0000-0000-0000-000000000000';
        ALTER TABLE image_upload_record ALTER COLUMN content_revision SET DEFAULT gen_random_uuid();
        ALTER TABLE image_upload_record ALTER COLUMN content_revision SET NOT NULL;
        CREATE OR REPLACE FUNCTION set_upload_content_revision() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
          PERFORM upload_revision_paths(NEW.image_paths), upload_revision_rotations(NEW.image_rotations);
          IF TG_OP='INSERT' THEN
            NEW.content_revision := gen_random_uuid();
          ELSIF (NEW.student_id,upload_revision_paths(NEW.image_paths),upload_revision_rotations(NEW.image_rotations))
             IS DISTINCT FROM (OLD.student_id,upload_revision_paths(OLD.image_paths),upload_revision_rotations(OLD.image_rotations)) THEN
            NEW.content_revision := gen_random_uuid();
          ELSE NEW.content_revision := OLD.content_revision;
          END IF;
          RETURN NEW;
        END $body$;
        DROP TRIGGER IF EXISTS trg_upload_content_revision ON image_upload_record;
        CREATE TRIGGER trg_upload_content_revision BEFORE INSERT OR UPDATE ON image_upload_record
          FOR EACH ROW EXECUTE FUNCTION set_upload_content_revision();
        """;
}
