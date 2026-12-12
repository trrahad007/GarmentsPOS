#!/usr/bin/env bash
# Starts GarmentsPOS for local development on macOS/Linux:
#   1. makes sure Docker is running and starts (or creates) the SQL Server 2022 container
#   2. keeps the SA password and connection string in .NET User Secrets (never in the repo)
#   3. runs the web app; in Development it migrates the database and seeds the demo accounts
# Usage: tools/start-dev.sh   (or double-click "tools/Start GarmentsPOS.command" in Finder)
set -euo pipefail
cd "$(dirname "$0")/.."

CONTAINER=garmentspos-sql
PROJECT=src/GarmentsPOS.Web

command -v dotnet >/dev/null || { echo "The .NET SDK was not found. Install .NET 10 from https://dotnet.microsoft.com/download"; exit 1; }
command -v docker >/dev/null || { echo "Docker was not found. Install Docker Desktop first."; exit 1; }

if ! docker info >/dev/null 2>&1; then
  echo "Starting Docker Desktop..."
  open -a Docker 2>/dev/null || true
  for _ in $(seq 1 90); do docker info >/dev/null 2>&1 && break; sleep 2; done
  docker info >/dev/null 2>&1 || { echo "Docker did not start. Open Docker Desktop and run this again."; exit 1; }
fi

port_in_use() { lsof -nP -iTCP:"$1" -sTCP:LISTEN >/dev/null 2>&1; }
secret() { dotnet user-secrets list --project "$PROJECT" 2>/dev/null | sed -n "s/^$1 = //p"; }

CONNECTION=$(secret "ConnectionStrings:Default")
if docker ps -a --format '{{.Names}}' | grep -qx "$CONTAINER"; then
  echo "Starting SQL Server container '$CONTAINER'..."
  docker start "$CONTAINER" >/dev/null
  OWN_CONTAINER=true
elif [ -n "$CONNECTION" ]; then
  echo "Using the database in your User Secrets (ConnectionStrings:Default); not creating a container."
  OWN_CONTAINER=false
else
  PASSWORD=$(secret "Dev:SqlPassword")
  if [ -z "$PASSWORD" ]; then
    PASSWORD="Gp$(openssl rand -hex 12)Sql1"
    dotnet user-secrets set "Dev:SqlPassword" "$PASSWORD" --project "$PROJECT" >/dev/null
  fi
  # Use 1433, or the next free port if another SQL Server (e.g. one you already run) holds it.
  SQL_PORT=1433
  while port_in_use "$SQL_PORT"; do SQL_PORT=$((SQL_PORT + 1)); done
  echo "Creating SQL Server 2022 container '$CONTAINER' on port $SQL_PORT (first run downloads the image)..."
  docker run --name "$CONTAINER" --platform linux/amd64 \
    -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$PASSWORD" \
    -p "$SQL_PORT:1433" -v garmentspos-sql-data:/var/opt/mssql \
    -d mcr.microsoft.com/mssql/server:2022-latest >/dev/null
  dotnet user-secrets set "ConnectionStrings:Default" \
    "Server=localhost,$SQL_PORT;Database=GarmentsPOS;User Id=sa;Password=$PASSWORD;TrustServerCertificate=True;Encrypt=True" \
    --project "$PROJECT" >/dev/null
  OWN_CONTAINER=true
fi

if [ "$OWN_CONTAINER" = true ]; then
  PASSWORD=${PASSWORD:-$(secret "Dev:SqlPassword")}
  echo "Waiting for SQL Server to accept connections..."
  ready=false
  for _ in $(seq 1 90); do
    for sqlcmd in /opt/mssql-tools18/bin/sqlcmd /opt/mssql-tools/bin/sqlcmd; do
      if docker exec "$CONTAINER" "$sqlcmd" -S localhost -U sa -P "$PASSWORD" -C -Q "SELECT 1" >/dev/null 2>&1; then ready=true; break 2; fi
    done
    sleep 2
  done
  $ready || { echo "SQL Server did not become ready. Check: docker logs $CONTAINER"; exit 1; }
fi

# Use 5126, or the next free port if another copy of the app is already running.
PORT=5126
while port_in_use "$PORT"; do PORT=$((PORT + 1)); done
[ "$PORT" = 5126 ] || echo "Port 5126 is busy (is an older copy of the app still running?), using $PORT instead."
URL="http://localhost:$PORT"

echo "Starting GarmentsPOS at $URL (sign in as admin / GarmentsDev2026). Press Ctrl+C to stop."
( sleep 15; open "$URL" 2>/dev/null || true ) &
exec dotnet run --project "$PROJECT" --launch-profile http --urls "$URL"
