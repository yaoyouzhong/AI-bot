"""Identity selection tests use fabricated markers, never real credentials."""
import os
import unittest
from unittest.mock import patch

import github_cli


class HttpSecretSelectionTests(unittest.TestCase):
    def setUp(self):
        self.env = {
            'GH_TOKEN': 'NONSECRET_DEFAULT_MARKER',
            'AIBOT_GITHUB_RELEASE_TOKEN': 'NONSECRET_HTTP_PLACEHOLDER',
            'HTTPS_PROXY': 'http://nonsecret-proxy.invalid:1234',
            'HTTP_PROXY': 'http://nonsecret-proxy.invalid:1234',
            'NO_PROXY': 'localhost',
            'SSL_CERT_FILE': '/nonsecret-ca-path',
            'NONSECRET_GUARD': 'keep',
        }

    def invoke(self, env, **kwargs):
        with patch.dict(os.environ, env, clear=True), \
             patch.object(github_cli, 'command', return_value=['mock-gh']), \
             patch.object(github_cli.subprocess, 'run') as run:
            github_cli.run_cli(['api', 'user'], **kwargs)
            self.assertEqual(dict(os.environ), env)
            return run.call_args.kwargs['env']

    def test_default_identity_is_unchanged(self):
        self.assertEqual(self.invoke(self.env)['GH_TOKEN'], self.env['GH_TOKEN'])

    def test_named_http_placeholder_reaches_only_cli_child(self):
        child = self.invoke(self.env, http_secret_name='AIBOT_GITHUB_RELEASE_TOKEN')
        self.assertEqual(child['GH_TOKEN'], self.env['AIBOT_GITHUB_RELEASE_TOKEN'])
        for key in self.env:
            if key != 'GH_TOKEN':
                self.assertEqual(child[key], self.env[key])

    def test_nonsecret_name_selector_applies_to_normal_callers(self):
        env = {**self.env, 'AIBOT_GITHUB_HTTP_SECRET_NAME': 'AIBOT_GITHUB_RELEASE_TOKEN'}
        self.assertEqual(self.invoke(env)['GH_TOKEN'], env['AIBOT_GITHUB_RELEASE_TOKEN'])

    def test_missing_binding_fails_before_any_client_or_fallback(self):
        env = {k: v for k, v in self.env.items() if k != 'AIBOT_GITHUB_RELEASE_TOKEN'}
        with patch.dict(os.environ, env, clear=True), patch.object(github_cli.subprocess, 'run') as run:
            with self.assertRaisesRegex(ValueError, 'binding is unavailable'):
                github_cli.run_cli(['api', 'user'], http_secret_name='AIBOT_GITHUB_RELEASE_TOKEN')
            run.assert_not_called()

    def test_unknown_or_empty_name_is_not_a_fallback(self):
        with patch.dict(os.environ, self.env, clear=True), patch.object(github_cli.subprocess, 'run') as run:
            for name in ('GH_TOKEN', 'OTHER_SECRET', ''):
                with self.assertRaisesRegex(ValueError, 'Unsupported'):
                    github_cli.run_cli(['api', 'user'], http_secret_name=name)
            run.assert_not_called()

    def test_enterprise_host_does_not_receive_release_profile(self):
        with patch.dict(os.environ, {**self.env, 'GH_HOST': 'example.invalid'}, clear=True), \
             patch.object(github_cli.subprocess, 'run') as run:
            with self.assertRaisesRegex(ValueError, 'requires github.com'):
                github_cli.run_cli(['api', 'user'], http_secret_name='AIBOT_GITHUB_RELEASE_TOKEN')
            run.assert_not_called()


if __name__ == '__main__':
    unittest.main()
