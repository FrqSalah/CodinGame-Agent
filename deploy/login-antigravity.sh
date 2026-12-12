#!/bin/bash
# Antigravity login, done once, by the user themselves:
#   ssh -t ovh-vps 'cd /opt/codingame-farm/repo && docker compose -f deploy/docker-compose.yml exec -it farm login-antigravity'
# Choose "Google OAuth", open the displayed link on another device, sign in,
# copy the code into this terminal, agree to trust the folder /data, then /quit.
set -euo pipefail
cd /data
exec setpriv --reuid=agent --regid=agent --init-groups \
  env HOME=/home/agent USER=agent PATH=/usr/local/bin:/usr/bin:/bin \
      DBUS_SESSION_BUS_ADDRESS="$FARM_AGENT_DBUS" AGY_CLI_DISABLE_AUTO_UPDATE=true \
      TERM="${TERM:-xterm-256color}" SSH_CONNECTION="${SSH_CONNECTION:-container 0 container 22}" \
      agy
