#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")/.."
s=${SBOX_ROOT:-"$HOME/.local/share/Steam/steamapps/common/sbox"}
m="$s/bin/managed"
runtime=("$s"/bin/dotnet/shared/Microsoft.NETCore.App/11.*)
out=.artifacts/native
mkdir -p "$out"
sdk=$(dotnet --list-sdks | awk '/^10\./ {gsub(/[][]/,"",$2); print $2 "/" $1}' | tail -1)
refs=()
for lib in "${runtime[-1]}"/*.dll "$m"/Sandbox.{Mounting,System,Graphics,Engine,Filesystem,Rendering,UI,Layout}.dll "$m"/Zio.dll; do
    case "${lib##*/}" in *.Native*.dll|*.native*.dll) continue ;; System.*|Microsoft.*|netstandard.dll|mscorlib.dll|Sandbox.*|Zio.dll) ;; *) continue ;; esac
    refs+=("-r:$lib")
done
compile() { dotnet "$sdk/Roslyn/bincore/csc.dll" -nologo -nostdlib -langversion:preview "${refs[@]}" "$@"; }
compile -target:library -out:$out/package.local.bf3.dll Mount/Code/*.cs
compile -target:exe -r:$out/package.local.bf3.dll -out:$out/Test.dll Tests/Test.cs
echo '{"runtimeOptions":{"tfm":"net11.0","framework":{"name":"Microsoft.NETCore.App","version":"11.0.0"}}}' > "$out/Test.runtimeconfig.json"
ulimit -c 0
export BF3_TOC="${BF3_ROOT:-$HOME/.local/share/Steam/steamapps/common/Battlefield 3}/Data/layout.toc"
if [[ -x "$s/bin/dotnet/dotnet" ]]; then
    exec "$s/bin/dotnet/dotnet" "$out/Test.dll" "$m" "$@"
fi
echo "Compiled mount and harness against Windows SDK. Runtime tests require Windows or Proton." >&2
