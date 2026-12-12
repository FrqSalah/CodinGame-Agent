#!/bin/bash
# Starts the agent's session (D-Bus bus + keyring, where Antigravity keeps its login),
# then the farm. The keyring lives in /home/agent, mounted from the VPS: it survives
# redeployments. Its password protects nothing more than the folder's permissions.
set -euo pipefail

as_agent() {
  setpriv --reuid=agent --regid=agent --init-groups \
    env HOME=/home/agent USER=agent PATH=/usr/local/bin:/usr/bin:/bin \
        DBUS_SESSION_BUS_ADDRESS="$FARM_AGENT_DBUS" "$@"
}

chown agent:agent /home/agent
install -d -o agent -g agent -m 700 /run/agent-dbus
if [ ! -S /run/agent-dbus/bus ]; then
  as_agent dbus-daemon --session --address="$FARM_AGENT_DBUS" --fork --nopidfile --nosyslog
fi
as_agent bash -c 'printf farm-keyring | gnome-keyring-daemon --unlock --components=secrets >/dev/null 2>&1; gnome-keyring-daemon --start --components=secrets >/dev/null 2>&1' || true

mkdir -p "$FARM_DATA"
exec dotnet /app/farm.dll "$@"
