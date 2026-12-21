#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
map=${1:?Pass the scene key or display name}
mode=${2:-}
steam=${STEAM_ROOT:-"$HOME/.local/share/Steam"}
game_dir() {
    local manifest name
    while IFS= read -r library; do
        manifest="$library/steamapps/appmanifest_$1.acf"
        [[ -f $manifest ]] || continue
        name=$(awk -F'"' '$2=="installdir"{print $4; exit}' "$manifest")
        if [[ -n $name && -d "$library/steamapps/common/$name" ]]; then
            echo "$library/steamapps/common/$name"
            return
        fi
    done < <(printf '%s\n' "$steam"; awk -F'"' '$2=="path"{print $4}' "$steam/steamapps/libraryfolders.vdf")
    echo "Steam app $1 is missing" >&2
    return 1
}
sbox=${SBOX_ROOT:-$(game_dir 590830)}
bf3=${BF3_ROOT:-$(game_dir 1238820)}
dll=${BF3_DLL:-.artifacts/native/package.local.bf3.dll}
compat="$(dirname "$(dirname "$sbox")")/compatdata/590830"
if [[ -z ${BF3_WINE:-} && -r "$compat/config_info" ]]; then
    lib=$(sed -n '3p' "$compat/config_info")
    BF3_WINE="${lib%/lib/}/bin/wine"
fi
[[ -x ${BF3_WINE:-} ]] || { echo 'Set BF3_WINE to the Wine executable' >&2; exit 1; }
export BF3_WINE WINEPREFIX=${WINEPREFIX:-"$PWD/.artifacts/sdk-prefix/pfx"}
mkdir -p "$WINEPREFIX"
if [[ ${BF3_JOIN:-0} == 1 && -d "$compat/pfx" && -x "$(dirname "$BF3_WINE")/../../proton" ]]; then
    export BF3_CLIENT_COMPAT=${BF3_CLIENT_COMPAT:-"$compat"}
fi
for file in "$sbox/sbox-server.exe" "$bf3/Data/layout.toc" "$dll"; do
    [[ -f $file ]] || { echo "Missing $file" >&2; exit 1; }
done
map=$(python3 Playtest/select_map.py "$map" "$mode" "$WINEPREFIX")
echo "Hosting $map"
host=.artifacts/host
mkdir -p "$host/mounts/BF3"
exec 9>"$host/host.lock"
flock -n 9 || { echo 'Server already running' >&2; exit 1; }
if [[ ${BF3_JOIN:-0} == 1 ]]; then
    client="$sbox/mounts/BF3/package.local.bf3.dll"
    if ! cmp -s "$client" "$dll"; then
        if pgrep -if '^([^ ]*[/\\])?sbox[.]exe( |$)' >/dev/null; then
            echo "Close the running s&box client before updating the mount." >&2
            exit 1
        fi
        mkdir -p "$(dirname "$client")"
        if [[ -f "$client" ]]; then cp "$client" .artifacts/previous-client.dll; fi
        temp=$(mktemp "$client.XXXXXX")
        install -m 644 "$dll" "$temp"
        mv "$temp" "$client"
    fi
fi
cp -a --reflink=auto "$sbox"/{addons,bin,core,sbox-server.exe} "$host/"
cp "$dll" "$host/mounts/BF3/package.local.bf3.dll"
mkdir -p "$host/addons/sandbox/Assets/scripts"
python3 Playtest/loadout.py "$host/addons/sandbox/Assets"
title=$(python3 Playtest/hostname.py)
python3 - "$host/addons/sandbox/sandbox.sbproj" <<'PY'
import json,sys,pathlib
p=pathlib.Path(sys.argv[1])
game=json.loads(p.read_text(encoding='utf-8-sig'))
addon=json.loads(pathlib.Path('Playtest/bf3alpha.sbproj').read_text())
game['Mounts']=list(dict.fromkeys(game.get('Mounts',[])+addon['Mounts']))
p.write_text(json.dumps(game,indent=2))
PY
bf3=$(realpath "$bf3")
export BF3_GAME_DIR="Z:${bf3//\//\\}" SteamAppId=590830 SteamGameId=590830
if [[ ${BF3_JOIN:-0} == 1 ]]; then
    SBOX_ROOT="$sbox" STEAM_ROOT="$steam" python3 Playtest/join.py "$host/logs/sbox-server.log" "$(date +%s%N)" 9>&- </dev/null &
fi
cd "$host"
"$BF3_WINE" ./sbox-server.exe +game facepunch.sandbox "mount://bf3/maps/$map.scene" +hostname "$title" 9>&-
