"""Offline relocation for the image identity migration. Requires psycopg 3, boto3 and Pillow."""
import argparse
import hashlib
import io
import json
import os
from pathlib import Path

import boto3
import psycopg
from botocore.exceptions import ClientError
from PIL import Image

MIME = {"image/jpeg": ".jpg", "image/png": ".png", "image/webp": ".webp"}


def check(ok, message):
    if not ok:
        raise RuntimeError(message)


def inventory(db):
    return [dict(image=str(image), file=file.hex, digest=digest, size=size, mime=mime,
                 source=key, target=f"uploads/originals/{file.hex}{MIME[mime]}",
                 student=hashlib.sha256(student.encode()).hexdigest())
            for image, file, digest, size, mime, key, student in db.execute("""
                SELECT i.image_id,f.file_id,f.content_sha256,f.byte_length,f.mime_type,f.object_key,i.student_id
                FROM image i JOIN image_file f ON i.current_file_id=f.file_id ORDER BY i.image_id""")]


def legacy(row):
    return f"uploads/originals/{row['student']}/{row['digest']}{MIME[row['mime']]}"


def verified(s3, bucket, key, row):
    with s3.get_object(Bucket=bucket, Key=key)["Body"] as stream:
        data = stream.read(row["size"] + 1)
    check(len(data) == row["size"] and hashlib.sha256(data).hexdigest() == row["digest"],
          "Unexpected bytes for " + row["image"])
    return data


def missing(error):
    return error.response["Error"]["Code"] in ("NoSuchKey", "404")


def process(db, s3, bucket, manifest, mode):
    db.execute("LOCK TABLE image,image_file,original_hold,tutoring_image IN SHARE ROW EXCLUSIVE MODE NOWAIT")
    rows = inventory(db)
    check(rows, "Empty catalog")
    if mode == "plan":
        for row in rows:
            check(row["source"] in (legacy(row), row["target"]), "Unrecognized original key")
            verified(s3, bucket, row["source"], row)
        with manifest.open("x", encoding="utf-8") as out:
            json.dump(dict(bucket=bucket, rows=rows), out, sort_keys=True)
            out.flush()
            os.fsync(out.fileno())
        return len(rows)

    saved = json.loads(manifest.read_text(encoding="utf-8"))
    check(saved["bucket"] == bucket and len(saved["rows"]) == len(rows), "Catalog changed")
    retired = []
    for planned, current in zip(saved["rows"], rows, strict=True):
        src, dst = planned["source"], current["target"]
        check(planned == dict(current, source=src) and src in (legacy(current), dst)
              and current["source"] in (src, dst), "Manifest does not match the live catalog")
        if mode == "apply" and current["source"] != dst:
            data = verified(s3, bucket, src, current)
            try:
                verified(s3, bucket, dst, current)
            except ClientError as error:
                if not missing(error):
                    raise
                s3.put_object(Bucket=bucket, Key=dst, ContentType=current["mime"], Body=data, IfNoneMatch="*")
        else:
            check(current["source"] == dst, "Apply relocation before verification or retirement")
        data = verified(s3, bucket, dst, current)
        if mode == "apply":
            with Image.open(io.BytesIO(data)) as image:
                width, height = image.size
                if image.getexif().get(274) in (5, 6, 7, 8):
                    width, height = height, width
                check(Image.MIME.get(image.format) == current["mime"], "Unexpected media type")
            changed = db.execute("""
                UPDATE image_file SET object_key=%s, width=%s, height=%s
                WHERE file_id=%s AND object_key=%s AND content_sha256=%s""",
                (dst, width, height, current["file"], current["source"], current["digest"]))
            check(changed.rowcount == 1, "Concurrent update")
        if mode == "retire" and src != dst:
            check(not db.execute("SELECT 1 FROM image_file WHERE object_key=%s", (src,)).fetchone(),
                  "Old key is still referenced")
            retired.append((src, current))
    for src, row in retired:
        try:
            verified(s3, bucket, src, row)
            s3.delete_object(Bucket=bucket, Key=src)
            try:
                s3.head_object(Bucket=bucket, Key=src)
            except ClientError as error:
                if missing(error):
                    continue
                raise
            raise RuntimeError("Object not retired")
        except ClientError as error:
            if not missing(error):
                raise
    return len(rows)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["plan", "apply", "verify", "retire"])
    parser.add_argument("manifest", type=Path)
    parser.add_argument("--offline-with-backup", action="store_true")
    args = parser.parse_args()
    if args.mode in ("apply", "retire") and not args.offline_with_backup:
        parser.error("Stop writers and confirm the verified backup with --offline-with-backup")
    os.umask(0o077)
    s3 = boto3.client("s3", endpoint_url=os.environ["S3_ENDPOINT"])
    with psycopg.connect(os.environ["STUDIA_PG_DSN"]) as db:
        count = process(db, s3, os.environ["S3_BUCKET"], args.manifest, args.mode)
    print(f"{args.mode}: {count} originals verified")


if __name__ == "__main__":
    main()
