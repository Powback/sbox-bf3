#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
for rid in linux-x64 win-x64; do
    out=$(mktemp -d)
    dotnet publish Probe -c Release -r "$rid" --self-contained -m:1 -p:DebugType=None -o "$out/tools"
    mkdir -p "$out/Mount/Code" "$out/Mount/Editor" .artifacts/dist
    cp Mount/Code/*.cs "$out/Mount/Code/"
    cp Mount/Editor/*.cs "$out/Mount/Editor/"
    cp Mount/bf3.sbproj "$out/Mount/"
    cp README.md "$out/"
    if [[ $rid == linux-x64 ]]; then
        sed '/^export PATH/d; /^command -v dotnet/,/^dotnet build/d; s|dotnet Probe/bin/Debug/net10.0/Probe.dll|./tools/Probe|g' setup.sh > "$out/setup.sh"
        chmod +x "$out/setup.sh"
    else
        sed '/^set "REV=/,/^dotnet build/d; s|dotnet Probe.*Probe.dll|tools\\Probe.exe|g; s/ and make sure Git and the .NET 10 SDK are installed//; s/$/\r/' setup.cmd > "$out/setup.cmd"
    fi
    file="$PWD/.artifacts/dist/sbox-bf3-$rid.zip"
    (cd "$out" && zip -q -r "$out/package.zip" tools Mount README.md setup.*)
    mv "$out/package.zip" "$file"
    rm -rf "$out"
done
