#!/usr/bin/env bash
# Keeps pharmacy-cs running on the staging box without systemd: user linger is off there, so a
# `systemctl --user` service would stop when the last SSH session ends. Cron runs this @reboot and every
# minute as a watchdog; `run.sh restart` (used by scripts/deploy.sh) stops the app first.
# Settings and secrets: ~/pharmacy-cs/.env (ASP.NET Core names, e.g. ConnectionStrings__Default="...").
set -u
APP_DIR="$HOME/pharmacy-cs"
PORT=8203
PIDFILE="$APP_DIR/storage/app.pid"
mkdir -p "$APP_DIR/storage/logs"

running() { [ -f "$PIDFILE" ] && kill -0 "$(cat "$PIDFILE")" 2>/dev/null; }
healthy() { curl -fsS -o /dev/null --max-time 10 "http://127.0.0.1:$PORT/up"; }
stop() {
    running || return 0
    kill "$(cat "$PIDFILE")"
    for _ in $(seq 30); do running || return 0; sleep 1; done
    kill -9 "$(cat "$PIDFILE")" 2>/dev/null || true
}

if [ "${1:-}" = restart ]; then
    stop
elif running; then
    # Started over a minute ago and not answering: hung, so restart it.
    healthy && exit 0
    [ "$(ps -o etimes= -p "$(cat "$PIDFILE")" | tr -d ' ')" -lt 60 ] && exit 0
    echo "$(date -Is) watchdog: /up failed, restarting" >> "$APP_DIR/storage/logs/app.log"
    stop
fi

cd "$APP_DIR/current" || exit 1
set -a; . "$APP_DIR/.env"; set +a
# ponytail: one append-only log; rotate with logrotate if it grows past a few hundred MB.
nohup ./Pharmacy >> "$APP_DIR/storage/logs/app.log" 2>&1 &
echo $! > "$PIDFILE"
