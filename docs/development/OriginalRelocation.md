# Original relocation

Deploy an Emenda reader that accepts path-free receipts before enabling the new Studia API. Keep writes and cleanup stopped during the cutover. Take a private PostgreSQL dump and a byte-verified object backup. Test the restore before switching keys.

Migration `20270101010000_ImageIdentity` retains the old table identity and its foreign keys by renaming it to `image`. Each row has an immutable student and upload digest plus a current file UUID and revision. `image_file` records object metadata, display variants and their exact source file. The `shared_original` read view joins only current files. No stored pixels change during relocation. The candidate queue survives admission rollback. The worker retires abandoned candidates after a day and superseded files after an hour, in batches of 32. Existing holds have no expiry.

Run the offline migration as the owner of `original_hold`. A database administrator can restore the backup separately. Before opening traffic check that the application role owns `image`, `image_file`, `image_request`, `image_candidate` and the `shared_original` view. Exercise a historical image read with the running service. A process health check alone cannot detect missing view privileges.

Set `ConnectionStrings__StudentDb` explicitly and run the candidate container with `--upgrade-images DATABASE` on the backed-up database and keep the service offline. Use Python 3 with psycopg 3, boto3 and Pillow. Set `STUDIA_PG_DSN`, `S3_ENDPOINT`, `S3_BUCKET` and AWS SDK credentials in the private operator environment. The credentials must allow exact-key reads, conditional creates and deletes in this service's original prefix. Use one new private manifest per cutover. Keep the file through verification.

```sh
python3 script/ops/relocate_originals.py plan originals.json
python3 script/ops/relocate_originals.py apply originals.json --offline-with-backup
python3 script/ops/relocate_originals.py verify originals.json
```

Compare every image UUID, student, hash, byte count and hold with the backup. Verify conversation references and current-file uniqueness. Repeat apply with the same manifest to recover an interrupted copy. Only after verification and with writers still stopped, retire the old keys.

```sh
python3 script/ops/relocate_originals.py retire originals.json --offline-with-backup
python3 script/ops/relocate_originals.py verify originals.json
```

Start the new reader, verify authorized reads, replay and conflict behavior, then re-enable traffic. On failure keep writes stopped. Restore the old object bytes and database dump together before starting the prior image. Retain the manifest for inspection of any newly copied objects. Never purge by prefix.
