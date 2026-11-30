#!/usr/bin/env bash
set -euo pipefail

bundle=$(cd -- "$(dirname -- "$0")" && pwd -P)
account=qidao-release
home=/var/lib/qidao-release
store=/srv/hundun-hotupdate/windows-mono-v1
public=/srv/hundun-resources/client-hotupdate/windows-mono-v1
tools=/srv/hundun-hotupdate-tools/windows-mono-v1
gate="/usr/local/libexec/qidao-hotupdate/publisher_ssh.py"
nginx_config=/etc/nginx/conf.d/hundun-resources.conf

test "$(id -u)" = 0
exec 9>/run/lock/qidao-hotupdate-install.lock
flock -n 9
/usr/bin/python3 -c 'import sys; assert sys.version_info >= (3, 11)'
systemctl is-active --quiet nginx
nginx -t
grep -Eq '^ssh-ed25519 [A-Za-z0-9+/=]+ qidao-hotupdate-publisher$' "$bundle/publisher.pub"
test "$(wc -l < "$bundle/publisher.pub")" -eq 1
ssh-keygen -lf "$bundle/publisher.pub" >/dev/null
hash=$(cat "$bundle/toolchain.sha256")
[[ "$hash" =~ ^[a-f0-9]{64}$ ]]
tool_names=(release_common.py release_package.py release_retention.py release_store.py)
check_toolchain() {
    local name sum
    for name in "${tool_names[@]}"; do
        sum=$(sha256sum -- "$1/$name")
        printf '%s %s\n' "$name" "${sum%% *}"
    done | sha256sum | cut -d ' ' -f 1
}
test "$(check_toolchain "$bundle")" = "$hash"

if ! getent passwd "$account" >/dev/null; then
    useradd --system --user-group --no-create-home --home-dir "$home" --shell /bin/sh "$account"
fi
test "$(getent passwd "$account" | cut -d: -f6,7)" = "$home:/bin/sh"
test "$(id -Gn "$account")" = "$account"

install -d -m 0755 -o root -g root "$home" "$home/.ssh" "$(dirname -- "$gate")"
install -d -m 0755 -o root -g root "$(dirname -- "$store")" "$(dirname -- "$public")" "$tools"
install -d -m 0700 -o "$account" -g "$account" "$store"
install -d -m 0755 -o "$account" -g "$account" "$public"
test "$(stat -c %d -- "$store")" = "$(stat -c %d -- "$public")"

if [[ ! -d "$tools/$hash" ]]; then
    tool_temp=$(mktemp -d "$tools/.install.XXXXXXXX")
    for name in "${tool_names[@]}"; do
        install -m 0644 -o root -g root "$bundle/$name" "$tool_temp/$name"
    done
    chmod 0755 "$tool_temp"
    mv -T -- "$tool_temp" "$tools/$hash"
fi
test "$(check_toolchain "$tools/$hash")" = "$hash"
install -m 0644 -o root -g root "$bundle/publisher_ssh.py" "$gate"

run_store() {
    runuser -u "$account" -- /usr/bin/python3 -E -s -B "$tools/$hash/release_store.py" \
        --root "$store" --request-b64 "$(cat "$bundle/$1.b64")"
}
if [[ ! -f "$store/store.json" ]]; then
    run_store init
fi
/usr/bin/python3 - "$store" "$bundle/init.b64" <<'PY'
import base64
import json
from pathlib import Path
import sys

store, request = map(Path, sys.argv[1:])
expected = json.loads(base64.b64decode(request.read_text().strip(), validate=True))
configured = json.loads((store / 'store.json').read_text())
if (configured.get('publicRoot') != expected['publicRoot'] or configured.get('acceptanceOnly')
        or configured.get('trustedConfig') != expected['config']):
    sys.exit('Existing store URL, trust or mode differs from requested production configuration.')
PY

config_stage=$(mktemp /etc/nginx/conf.d/.qidao-hotupdate.XXXXXXXX)
trap 'rm -f -- "$config_stage"' EXIT
cp -p -- "$nginx_config" "$config_stage"
/usr/bin/python3 - "$config_stage" "$bundle/nginx-hotupdate.location.conf" <<'PY'
from pathlib import Path
import re
import sys

config, snippet = map(Path, sys.argv[1:])
text = config.read_text()
location = snippet.read_text().split('location ^~ ', 1)[1].splitlines()
location[0] = 'location ^~ ' + location[0]
block = '\n'.join('    ' + line for line in location) + '\n\n'
if block not in text:
    if '/client-hotupdate/windows-mono-v1/' in text:
        sys.exit('Existing hot-update route differs. Review the active Nginx config.')
    fallback = list(re.finditer(r'(?m)^    location / \{\s*\n        return 404;\s*\n    \}', text))
    if len(fallback) != 1 or not re.search(r'(?m)^    listen 18761;', text):
        sys.exit('Expected Nginx resource server block was not found.')
    pos = fallback[0].start()
    config.write_text(text[:pos] + block + text[pos:])
PY
if ! cmp -s -- "$nginx_config" "$config_stage"; then
    backup=$(mktemp /etc/nginx/conf.d/hundun-resources.conf.pre-hotupdate.XXXXXXXX)
    cp -p -- "$nginx_config" "$backup"
    mv -T -- "$config_stage" "$nginx_config"
    if ! nginx -t || ! systemctl reload nginx; then
        cp -p -- "$backup" "$nginx_config"
        nginx -t && systemctl reload nginx
        exit 1
    fi
    printf 'Nginx backup: %s\n' "$backup"
fi

auth_stage=$(mktemp "$home/.ssh/.authorized_keys.XXXXXXXX")
printf 'restrict,command="/usr/bin/python3 -E -s -B %s" %s\n' "$gate" "$(cat "$bundle/publisher.pub")" > "$auth_stage"
chmod 0644 "$auth_stage"
if [[ -e "$home/.ssh/authorized_keys" ]] && ! cmp -s -- "$auth_stage" "$home/.ssh/authorized_keys"; then
    rm -f -- "$auth_stage"
    printf '%s\n' 'Existing release key differs. Review before rotating it.' >&2
    exit 1
fi
mv -T -- "$auth_stage" "$home/.ssh/authorized_keys"
run_store state | /usr/bin/python3 -c 'import json,sys; r=json.load(sys.stdin); print(json.dumps({"currentId":r["state"]["currentId"],"highestSequence":r["state"]["highestSequence"],"freeBytes":r["freeBytes"],"pendingRecovery":r["pendingRecovery"]}))'
