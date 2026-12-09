"""Run the real GitHub CLI without a visible Windows console or PATH GUI shim."""
import os
import json
import re
from pathlib import Path
import shutil
import struct
import subprocess
import sys


def _console_executable(path):
    try:
        with path.open('rb') as source:
            header = source.read(64)
            if header[:2] != b'MZ' or len(header) != 64:
                return False
            source.seek(struct.unpack_from('<I', header, 60)[0])
            pe = source.read(94)
            return pe[:4] == b'PE\0\0' and len(pe) == 94 and struct.unpack_from('<H', pe, 92)[0] == 3
    except (OSError, struct.error):
        return False


def executable():
    if os.name != 'nt':
        found = shutil.which('gh')
        if found:
            return found
    else:
        candidates = [Path(base)/'GitHub CLI/gh.exe' for base in
                      (os.environ.get('ProgramFiles', ''), os.environ.get('ProgramW6432', ''),
                       os.environ.get('ProgramFiles(x86)', '')) if base]
        candidates += [Path(base)/'gh.exe' for base in os.get_exec_path() if base]
        for path in candidates:
            if _console_executable(path):
                return str(path.resolve())
    raise FileNotFoundError('No console GitHub CLI executable found; GUI shims are not used.')


def command(args):
    return [executable(), *args]


def _cli_environment(http_secret_name=None):
    env = {**os.environ, 'GH_PROMPT_DISABLED': '1', 'GH_PAGER': 'cat'}
    selected = http_secret_name if http_secret_name is not None else env.get('AIBOT_GITHUB_HTTP_SECRET_NAME')
    if selected is not None:
        # Explicit opt-in to a Cloud HTTP network-secret binding. The platform
        # gives this process a placeholder and substitutes the real credential
        # at the allowed HTTPS destination. Never inspect or persist its value.
        if selected != 'AIBOT_GITHUB_RELEASE_TOKEN':
            raise ValueError('Unsupported GitHub HTTP secret name')
        if selected not in env:
            raise ValueError('Selected GitHub HTTP secret binding is unavailable')
        if env.get('GH_HOST', 'github.com').lower() != 'github.com':
            raise ValueError('The release HTTP secret profile requires github.com')
        # Scope selection to this CLI child, preserving the parent's identity,
        # proxy, CA trust, guard variables and the original network binding.
        env['GH_TOKEN'] = env[selected]
    return env


def run_cli(args, *, cwd=None, check=True, timeout=None, http_secret_name=None):
    options = {}
    if os.name == 'nt':
        startup = subprocess.STARTUPINFO()
        startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
        startup.wShowWindow = subprocess.SW_HIDE
        options = {'creationflags': subprocess.CREATE_NO_WINDOW, 'startupinfo': startup}
    env = _cli_environment(http_secret_name)
    return subprocess.run(command(args), cwd=cwd, stdin=subprocess.DEVNULL, capture_output=True,
                          check=check, timeout=timeout, env=env, **options)


def release_view_identity(repository, tag, *, json_call=None):
    """Use apiUrl, available on both older and newer gh, not databaseId."""
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", repository):
        raise ValueError("Invalid GitHub repository")
    if json_call is None:
        json_call = lambda args: json.loads(run_cli(args, timeout=90).stdout)
    view = json_call(["release", "view", tag, "--repo", repository,
                      "--json", "apiUrl,tagName,isDraft"])
    match = re.fullmatch(r"https://api.github.com/repos/" + re.escape(repository) + r"/releases/([1-9]\d*)",
                         view.get("apiUrl", ""), flags=re.IGNORECASE)
    if not match or view.get("tagName") != tag or type(view.get("isDraft")) is not bool:
        raise ValueError("Remote release identity mismatch")
    return {"databaseId": int(match[1]), "tagName": tag, "isDraft": view["isDraft"]}


if __name__ == '__main__':
    result = run_cli(sys.argv[1:], check=False)
    sys.stdout.buffer.write(result.stdout)
    sys.stderr.buffer.write(result.stderr)
    raise SystemExit(result.returncode)
