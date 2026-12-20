#!/usr/bin/env python3
"""Owner-only feedback access. Credentials and private exports stay outside the repository."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import urllib.error
import urllib.request
import webbrowser

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('action', choices=['list', 'export', 'review', 'reopen', 'open'])
parser.add_argument('id', nargs='?')
args = parser.parse_args()
origin = os.environ.get('SOUNDMAP_FEEDBACK_ORIGIN', 'https://soundmap-production-6ce5.up.railway.app').rstrip('/')
folder = Path.home() / '.config' / 'soundmap'
key = (folder / 'feedback-admin-key').read_text().strip()
if args.action == 'open':
    if sys.platform != 'darwin':
        parser.error('Open the /feedback page and use your private Railway SOUNDMAP_FEEDBACK_KEY.')
    subprocess.run(['pbcopy'], input=key, text=True, check=True)
    webbrowser.open(origin + '/feedback')
    print('Private inbox opened. Paste the key from your clipboard, then unlock. Do not share the key.')
    sys.exit(0)
headers = {'Authorization': 'Bearer ' + key, 'Origin': origin}
route = '/api/feedback/inbox'
data = None
if args.action in ['review', 'reopen']:
    if not args.id or len(args.id) != 32 or any(c not in '0123456789abcdef' for c in args.id):
        parser.error('Supply the exact feedback ID.')
    route += '/' + args.id
    headers['Content-Type'] = 'application/json'
    data = json.dumps({'reviewed': args.action == 'review'}).encode()
request = urllib.request.Request(origin + route, headers=headers, data=data, method='PATCH' if data else 'GET')
try:
    with urllib.request.urlopen(request, timeout=30) as response:
        result = json.load(response)
except urllib.error.HTTPError as error:
    print('Inbox request failed (HTTP %s). Check service health and the private key.' % error.code, file=sys.stderr)
    sys.exit(1)
if args.action == 'export':
    output = folder / 'feedback-export.json'
    descriptor = os.open(output, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(descriptor, 'w') as file:
        json.dump(result, file, ensure_ascii=False, indent=2)
    print(output)
else:
    print(json.dumps(result, ensure_ascii=False, indent=2))
