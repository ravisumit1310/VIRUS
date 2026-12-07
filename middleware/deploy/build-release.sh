#!/usr/bin/env bash
set -euo pipefail

repo_root=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
output_dir=${1:?Usage: build-release.sh OUTPUT_DIR}
mkdir -p "$output_dir/gateway" "$output_dir/mcp"

dotnet restore "$repo_root/middleware/Checks/Jarvis.Checks.csproj" --locked-mode
dotnet restore "$repo_root/MCP/Jarvis.Mcp.csproj" --locked-mode
dotnet build "$repo_root/middleware/Checks/Jarvis.Checks.csproj" -c Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet build "$repo_root/MCP/Jarvis.Mcp.csproj" -c Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false
dotnet "$repo_root/middleware/Checks/bin/Release/net10.0/Jarvis.Checks.dll"
python3 "$repo_root/middleware/deploy/check-release.py"
dotnet publish "$repo_root/middleware/Jarvis.Middleware.csproj" -c Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -o "$output_dir/gateway"
dotnet publish "$repo_root/MCP/Jarvis.Mcp.csproj" -c Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -o "$output_dir/mcp"

tar -C "$output_dir" -czf "$output_dir/release.tar.gz" gateway mcp
openssl dgst -sha256 -r "$output_dir/release.tar.gz" | awk '{print $1}' > "$output_dir/release.tar.gz.sha256"
