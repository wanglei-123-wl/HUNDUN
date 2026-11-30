"""Restrict the deployment key to this channel's release commands."""
import base64
import json
import os
from pathlib import Path
import re
import shlex
import sys


ROOT = '/srv/hundun-hotupdate/windows-mono-v1'
TOOLS = '/srv/hundun-hotupdate-tools/windows-mono-v1'
PUBLIC_BASE = 'http://127.0.0.1:18761/client-hotupdate/windows-mono-v1'
ACTIONS = {'state', 'offer', 'receive', 'publish', 'plan'}


def release_command(original):
    args = shlex.split(original)
    if len(args) != 6 or args[0] != 'python3' or args[2:5] != ['--root', ROOT, '--request-b64']:
        raise ValueError('Expected a hot-update store command.')
    match = re.fullmatch(re.escape(TOOLS) + r'/([0-9a-f]{64})/release_store\.py', args[1])
    if not match or not 0 < len(args[5]) <= 8192:
        raise ValueError('Invalid toolchain path or request length.')
    request = json.loads(base64.b64decode(args[5], validate=True))
    if not isinstance(request, dict) or request.get('toolchainSha256') != match[1]:
        raise ValueError('Request does not identify this toolchain.')
    if request.get('action') not in ACTIONS:
        raise ValueError('Operation is outside the release account scope.')
    if request['action'] == 'publish' and request.get('publicBaseUrl') != PUBLIC_BASE:
        raise ValueError('Publishing requires the resource server loopback URL.')
    if not Path(args[1]).is_file():
        raise ValueError('Install the matching release toolchain as an administrator first.')
    return args[1:]


if __name__ == '__main__':
    try:
        command = release_command(os.environ.get('SSH_ORIGINAL_COMMAND', ''))
    except (ValueError, TypeError) as error:
        sys.exit(f'QiDao release account: {error}')
    os.umask(0o077)
    python = '/usr/bin/python3'
    os.execve(python, [python, '-E', '-s', '-B', *command], {'PATH': '/usr/bin:/bin', 'LANG': 'C.UTF-8'})
