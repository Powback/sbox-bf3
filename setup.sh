#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
export PATH="$HOME/.dotnet:$PATH"
root=${1:-${BF3_ROOT:-"$HOME/.local/share/Steam/steamapps/common/Battlefield 3"}}
if [[ ! -f "$root/Data/layout.toc" ]]; then
    echo "Pass the Battlefield 3 installation folder to setup.sh. Expected $root/Data/layout.toc" >&2
    exit 1
fi
command -v dotnet >/dev/null || { echo "Install the .NET 10 SDK first." >&2; exit 1; }
revision=8d441789cf3144add46c09559549f3b2ee309559
if [[ ! -f .deps/Rime/RimeLibLite/RimeLibLite.csproj ]]; then
    mkdir -p .deps/Rime
    git init -q .deps/Rime
    git -C .deps/Rime fetch --depth 1 https://github.com/ModdersLink/Rime.git "$revision"
    git -C .deps/Rime checkout --detach "$revision"
fi
dotnet build Probe -m:1
dotnet Probe/bin/Debug/net10.0/Probe.dll catalog "$root"
client=${2:-${SBOX_ROOT:-"$HOME/.local/share/Steam/steamapps/common/sbox"}}
if [[ "$client" != --editor-only ]]; then
    dotnet Probe/bin/Debug/net10.0/Probe.dll install "$client"
fi
echo "Ready. For editor placement, open $PWD/Mount/bf3.sbproj."
