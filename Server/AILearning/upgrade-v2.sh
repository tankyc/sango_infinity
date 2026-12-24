#!/usr/bin/env bash
# Upgrade the documented systemd + nginx V1 installation only.
set -euo pipefail
umask 077
cd -- "$(dirname -- "$0")"
target=/opt/sango-ai
unit=/etc/systemd/system/ai-learning.service
envfile=/etc/sango-ai.env
[[ $EUID -eq 0 ]] || { echo 'Run with sudo bash upgrade-v2.sh'; exit 1; }
[[ -f "$target/server.cjs" && -f "$unit" && -f "$target/ai-learning.nginx.conf" ]] ||
  { echo 'Expected the documented V1 layout. Use the manual upgrade guide.'; exit 1; }
[[ "$(pwd -P)" != "$target" ]] || { echo 'Unpack the release in a separate directory first.'; exit 1; }
nodebin=$(command -v node)
[[ $nodebin =~ ^/[a-zA-Z0-9_./-]+$ ]] || exit 1
"$nodebin" -e 'if(Number(process.versions.node.split(".")[0])<24)process.exit(1)'
"$nodebin" --test server.test.cjs learning-v2.test.cjs
nginx -t
nginx -T 2>/dev/null | grep -F 'include /opt/sango-ai/ai-learning.nginx.conf;' >/dev/null ||
  { echo 'Missing the expected Nginx include. See UPGRADE.md.'; exit 1; }
grep -Fxq 'Environment=AI_DATA=/var/lib/sango-ai' "$unit" || { echo 'Custom data directory. Use manual upgrade.'; exit 1; }
grep -Fxq 'Environment=PORT=3018' "$unit" || { echo 'Custom port. Use manual upgrade.'; exit 1; }
if [[ -f "$envfile" ]] && ! grep -Eq '^AI_ADMIN_TOKEN=.{32,}$' "$envfile"; then
  echo "Existing $envfile lacks AI_ADMIN_TOKEN. See UPGRADE.md."; exit 1
fi
backup=$(mktemp -d /var/backups/sango-ai.XXXXXXXX)
printf 'Backup: %s\n' "$backup"
cp -a "$target" "$backup/service"
cp -a "$unit" "$backup/ai-learning.service"
if [[ -f "$envfile" ]]; then cp -a "$envfile" "$backup/"; fi
rollback(){
  trap - ERR
  echo 'Upgrade failed. Restoring previous service files.' >&2
  cp -a "$backup/service/." "$target/"
  cp -a "$backup/ai-learning.service" "$unit"
  systemctl daemon-reload
  systemctl restart ai-learning
  nginx -t && systemctl reload nginx
  exit 1
}
trap rollback ERR
systemctl stop ai-learning
mkdir "$backup/database"
cp -a /var/lib/sango-ai/. "$backup/database/"
if [[ ! -f "$envfile" ]]; then
  "$nodebin" -e 'process.stdout.write("AI_ADMIN_TOKEN="+require("node:crypto").randomBytes(32).toString("hex")+"\n")' > "$envfile"
fi
install -m 0644 server.cjs learning-v2.cjs admin.html admin.js admin.css ai-learning.nginx.conf "$target/"
sed "s|^ExecStart=/usr/bin/node |ExecStart=$nodebin |" ai-learning.service > "$backup/new.service"
install -m 0644 "$backup/new.service" "$unit"
nginx -t
systemctl daemon-reload
systemctl restart ai-learning
"$nodebin" verify.cjs http://127.0.0.1:3018
curl -fsS --retry 3 --retry-connrefused --max-time 5 http://127.0.0.1:3019/ -o /dev/null
systemctl reload nginx
trap - ERR
echo "Local checks passed. Admin is loopback-only. Token file: $envfile"
echo "Verify the public URL with: node verify.cjs http://139.155.98.66"
