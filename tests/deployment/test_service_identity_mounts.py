#!/usr/bin/env python3
"""Validate actual start scripts without touching a Docker daemon or existing containers.

Covers the Student side of the ADR-0014 service identity mounts: the public
key ring directory is mounted read-only and invalid inputs stop the script
before any docker query. The Mistake signing-key side moved to the external
Emenda repository together with the service (ADR-0031).
"""
import json, os, pathlib, subprocess, tempfile, unittest

ROOT = pathlib.Path(__file__).resolve().parents[2]

class ServiceIdentityMounts(unittest.TestCase):
    def test_compatibility_public_only_and_fail_before_container_mutation(self):
        with tempfile.TemporaryDirectory(prefix='ruoyu-auth-mounts-') as temporary:
            directory=pathlib.Path(temporary); log=directory/'calls.jsonl'
            fake=directory/'docker';fake.write_text('#!/usr/bin/env python3\nimport json,os,sys\nwith open(os.environ["DOCKER_CALL_LOG"],"a") as log: log.write(json.dumps(sys.argv[1:])+"\\n")\n');fake.chmod(0o700)
            env_file=directory/'auth.env';env_file.write_text('NonSecretPath=/run/key.pem\n');env_file.chmod(0o600)
            public=directory/'public';public.mkdir();(public/'key.pem').write_text('public-file-canary')
            def run(variables):
                if log.exists(): log.unlink()
                environment={'PATH':str(directory)+':'+os.environ['PATH'],'STUDIA_IMAGE':'studia:test','DOCKER_CALL_LOG':str(log),**variables}
                result=subprocess.run(['bash',str(ROOT/'start.sh')],env=environment,capture_output=True,text=True)
                calls=[json.loads(line) for line in log.read_text().splitlines()] if log.exists() else []
                self.assertNotIn('private-file-canary',result.stdout+result.stderr+json.dumps(calls))
                return result,calls
            result,calls=run({})
            self.assertEqual(0,result.returncode);launch=next(call for call in calls if call[0]=='run')
            self.assertNotIn('--mount',launch);self.assertNotIn('--env-file',launch)
            prefix,suffix='STUDENT_SERVICE_AUTH','PUBLIC_KEYS_DIR'
            values={prefix+'_ENV_FILE':str(env_file),prefix+'_'+suffix:str(public)}
            result,calls=run(values);self.assertEqual(0,result.returncode)
            launch=next(call for call in calls if call[0]=='run');self.assertIn('type=bind,source='+str(public)+',target=/run/ruoyu/mistake-public-keys,readonly',launch)
            self.assertIn(str(env_file),launch)
            # Invalid key path/env permissions must not even query, stop or remove an existing container.
            bad={**values,prefix+'_'+suffix:str(directory/'missing')}
            result,calls=run(bad);self.assertNotEqual(0,result.returncode);self.assertEqual([],calls)
            env_file.chmod(0o644);result,calls=run(values);self.assertNotEqual(0,result.returncode);self.assertEqual([],calls)

if __name__=='__main__': unittest.main()
