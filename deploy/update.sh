#!/bin/bash
# Run every 2 minutes by codingame-farm-update.timer. Deploys the "deploy" branch,
# which the CI moves forward only when the build, the tests and the image succeeded.
# The body is in a function: bash reads all of it before running it, so this
# script can update itself safely.
main() {
  set -euo pipefail
  cd /opt/codingame-farm/repo
  git fetch --quiet origin deploy
  local target current
  target=$(git rev-parse FETCH_HEAD)
  current=$(git rev-parse HEAD)
  if [ "$target" = "$current" ] && [ "${1:-}" != "--force" ]; then
    exit 0
  fi
  echo "deploying ${current:0:7} -> ${target:0:7}"
  git -c advice.detachedHead=false checkout --quiet --detach "$target"
  docker compose -f deploy/docker-compose.yml up -d --build --remove-orphans
  docker image prune -f >/dev/null
  echo "deployed ${target:0:7}"
}
main "$@"
exit
