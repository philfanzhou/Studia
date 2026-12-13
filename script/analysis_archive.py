"""Import and read formal reports through a student- and subject-scoped Studia grant."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import sys
from urllib.error import HTTPError
from urllib.parse import urlsplit, urlencode
from urllib.request import HTTPRedirectHandler, Request, build_opener
from uuid import UUID


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def sha(data):
    return hashlib.sha256(data).hexdigest()


def check(ok, reason):
    if not ok:
        raise ValueError(reason)


def local_file(folder, name):
    check(name and name not in (".", "..") and not any(c in name for c in "/\\:") and
          Path(name).name == name, "Expected a single file name")
    path = folder / name
    check(not path.is_symlink() and path.resolve().parent == folder.resolve(), "Unexpected file path")
    return path


def prepare(path):
    doc = json.loads(path.read_text(encoding="utf-8-sig"))
    UUID(doc["requestId"])
    total = 0
    for entry in doc["files"]:
        src = local_file(path.parent, entry["name"])
        total += src.stat().st_size
        check(src.stat().st_size <= 8 * 1024**2 and total <= 12 * 1024**2, "Attachment limit exceeded")
        data = src.read_bytes()
        check(entry.get("sha256", sha(data)) == sha(data), "Attachment hash mismatch")
        entry.update(sha256=sha(data), content=base64.b64encode(data).decode("ascii"))
    return doc


class Archive:
    def __init__(self, host, student, key):
        parsed = urlsplit(host)
        check(parsed.hostname and not parsed.username and not parsed.password and not parsed.query and
              not parsed.fragment and (parsed.scheme == "https" or
              (parsed.scheme == "http" and parsed.hostname in ("127.0.0.1", "localhost", "::1"))), "Use HTTPS")
        self.root = host.rstrip("/") + "/api/students/" + str(student) + "/analysis-reports"
        self.student = student
        self.key = key
        self.opener = build_opener(NoRedirect)

    def call(self, suffix, doc=None, binary=False):
        data = json.dumps(doc, ensure_ascii=False, allow_nan=False).encode() if doc is not None else None
        req = Request(self.root + suffix, data, {"Authorization": "Bearer " + self.key,
                      "Content-Type": "application/json", "X-Archive-Audience": "private"})
        with self.opener.open(req, timeout=45) as response:
            return response.read() if binary else json.load(response)

    def read(self, report, version, output=None):
        path = f"/{report}/revisions/{version}"
        result = self.call(path)
        check(UUID(result["studentId"]) == self.student and UUID(result["id"]) == report and
              result["revision"] == version, "Unexpected learner or revision")
        if output:
            output.mkdir(mode=0o700, parents=True, exist_ok=False)
        for f in result["files"]:
            content = self.call(path + "/files/" + str(UUID(f["id"])), binary=True)
            check(sha(content) == f["sha256"], "Saved bytes differ")
            if output:
                with local_file(output, f["name"]).open("xb") as stream:
                    stream.write(content)
        if output:
            with (output / "revision.manifest").open("x", encoding="utf-8") as stream:
                json.dump(result, stream, ensure_ascii=False, indent=2)
        return result

    def save(self, doc, report=None):
        check(bool(report) == (doc["expectedRevision"] > 0), "Use --report only when revising")
        receipt = self.call(f"/{report}/revisions" if report else "", doc)
        target = UUID(receipt["id"])
        check(report is None or report == target, "Unexpected report")
        saved = self.read(target, receipt["revision"])

        def materials(files):
            return sorted((f["name"], f["purpose"], f["audience"], f["sha256"]) for f in files)

        previous = str(UUID(doc["previousReport"])) if doc.get("previousReport") else None
        check(saved["digest"] == receipt["digest"] and saved["body"] == doc["body"] and
              saved["revision"] == doc["expectedRevision"] + 1 and
              all(saved[key] == doc[key] for key in ("subject", "term", "analysisDate")) and
              saved.get("previousReport") == previous and
              saved.get("previousRevision") == doc.get("previousRevision") and
              any(v["revision"] == saved["revision"] and v["reason"] == doc["reason"]
                  for v in saved["versions"]) and
              materials(doc["files"]) == materials(saved["files"]), "Read-back mismatch")
        return receipt


def main():
    os.umask(0o077)
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--student", type=UUID, required=True)
    commands = parser.add_subparsers(dest="action", required=True)
    listing = commands.add_parser("list")
    listing.add_argument("--page", type=int, default=1)
    listing.add_argument("--term")
    get = commands.add_parser("read")
    get.add_argument("report", type=UUID)
    get.add_argument("revision", type=int)
    get.add_argument("--out", type=Path)
    save = commands.add_parser("save")
    save.add_argument("manifest", type=Path)
    save.add_argument("--report", type=UUID)
    args = parser.parse_args()
    api = Archive(os.environ["STUDIA_ARCHIVE_URL"], args.student, os.environ["STUDIA_ARCHIVE_KEY"])
    if args.action == "save":
        result = api.save(prepare(args.manifest), args.report)
    elif args.action == "list":
        query = {"page": args.page}
        if args.term:
            query["term"] = args.term
        result = api.call("?" + urlencode(query))
    else:
        result = api.read(args.report, args.revision, args.out)
    print(json.dumps(result, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    try:
        main()
    except HTTPError as exc:
        sys.exit(f"Studia returned HTTP {exc.code}. Check access and current revision before retrying.")
    except (OSError, KeyError, TypeError, ValueError) as exc:
        sys.exit(str(exc))
