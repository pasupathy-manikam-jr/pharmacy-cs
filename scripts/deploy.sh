#!/usr/bin/env bash
# Deploys the Release workflow's bundle for a commit (default: origin/main) to the staging box, from this Mac:
# the server fetches the artifact, unpacks it into releases/<sha>, runs the migrations, `current` flips and the
# app restarts (deploy/run.sh; cron keeps it up). Nothing is built on the server.
# The app listens on 127.0.0.1:8203 and is served at https://ui.staging.oriclabdev.com/pharmacy-cs.
# Rollback: scripts/deploy.sh <older-sha> (reuses the release if still on the server). Migrations only go
# forward: a rollback past a schema change needs `./Pharmacy` of the newer release or a DB restore.
set -euo pipefail

HOST=${DEPLOY_HOST:-stagingoriclabde@demo.admin.staging.oriclabdev.com}
APP=pharmacy-cs
PORT=8203
SHA=${1:-$(git rev-parse origin/main)}

ssh "$HOST" "test -d ~/$APP/releases/$SHA" || {
    RUN=$(gh run list --workflow release.yml --commit "$SHA" --status success -L 1 --json databaseId -q '.[0].databaseId')
    [ -n "$RUN" ] || { echo "No successful Release run for $SHA"; exit 1; }
    ARTIFACT=$(gh api "repos/{owner}/{repo}/actions/runs/$RUN/artifacts" -q ".artifacts[] | select(.name == \"$APP-$SHA\") | .id")
    URL=$(curl -fsS -o /dev/null -w '%{redirect_url}' -H "Authorization: Bearer $(gh auth token)" \
        "https://api.github.com/repos/$(gh repo view --json nameWithOwner -q .nameWithOwner)/actions/artifacts/$ARTIFACT/zip")
    ssh "$HOST" "set -e; mkdir -p ~/$APP/releases ~/$APP/storage; cd ~/$APP; TMP=\$(mktemp -d); curl -fsS --max-time 300 -o \$TMP/a.zip '$URL'
        unzip -q \$TMP/a.zip -d \$TMP; mkdir -p releases/$SHA; tar -xzf \$TMP/$APP.tar.gz -C releases/$SHA; rm -rf \$TMP
        ln -s ../../storage releases/$SHA/storage"
}

ssh "$HOST" "set -e; cd ~/$APP
    test -f .env || { echo 'missing ~/$APP/.env'; exit 1; }
    (cd releases/$SHA && set -a && . ../../.env && set +a && ./Pharmacy migrate)
    ln -sfn releases/$SHA current
    cp current/deploy/run.sh run.sh && chmod +x run.sh
    crontab -l | grep -q '$APP/run.sh' || (crontab -l; echo '@reboot \$HOME/$APP/run.sh'; echo '* * * * * \$HOME/$APP/run.sh') | crontab -
    ./run.sh restart
    for i in \$(seq 20); do curl -fsS -o /dev/null http://127.0.0.1:$PORT/up && break; sleep 1; done
    curl -fsS -o /dev/null -w 'login HTTP %{http_code}\n' http://127.0.0.1:$PORT/$APP/login
    ls -1t releases | tail -n +4 | grep -v $SHA | xargs -r -I{} rm -rf releases/{}"
echo "Deployed $SHA"
