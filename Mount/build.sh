#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")/.."
s=${SBOX_ROOT:-"$HOME/.local/share/Steam/steamapps/common/sbox"}
m="$s/bin/managed"
runtime=("$s"/bin/dotnet/shared/Microsoft.NETCore.App/11.*)
out=.artifacts/native
if [[ ${1:-} == --client ]]; then
    out=.artifacts/client
    mkdir -p "$out"
    cp "$s/mounts/BF3/package.local.bf3.dll" "$out/"
fi
mkdir -p "$out"
sdk=$(dotnet --list-sdks | awk '/^10\./ {gsub(/[][]/,"",$2); print $2 "/" $1}' | tail -1)
refs=()
for lib in "${runtime[-1]}"/*.dll "$m"/Sandbox.{Mounting,System,Graphics,Engine,Filesystem,Rendering,UI,Layout}.dll "$m"/Zio.dll; do
    case "${lib##*/}" in *.Native*.dll|*.native*.dll) continue ;; System.*|Microsoft.*|netstandard.dll|mscorlib.dll|Sandbox.*|Zio.dll) ;; *) continue ;; esac
    refs+=("-r:$lib")
done
compile() { dotnet "$sdk/Roslyn/bincore/csc.dll" -nologo -nostdlib -langversion:preview "${refs[@]}" "$@"; }
if [[ ${1:-} == --package ]]; then
    dotnet build Runtime -c Release -m:1
    resources=()
    for file in Runtime/bin/Release/net10.0/{Runtime,RimeLib*,Newtonsoft.Json,ICSharpCode.SharpZipLib,SharpDX*}.dll; do
        resources+=("-resource:$file,${file##*/}")
    done
    compile -target:library -optimize+ -define:BF3_CLIENT "${resources[@]}" -out:$out/package.local.bf3.dll Mount/Code/*.cs Runtime/Loader.cs Runtime/ArchiveCache.cs
    set -- --client
elif [[ ${1:-} != --client ]]; then
    compile -target:library -out:$out/package.local.bf3.dll Mount/Code/*.cs
fi
defines=()
if [[ ${1:-} == --client ]]; then defines=(-define:BF3_CLIENT); fi
compile "${defines[@]}" -target:exe -r:$out/package.local.bf3.dll -out:$out/Test.dll Tests/Test.cs
echo '{"runtimeOptions":{"tfm":"net11.0","framework":{"name":"Microsoft.NETCore.App","version":"11.0.0"}}}' > "$out/Test.runtimeconfig.json"
ulimit -c 0
export BF3_TOC="${BF3_ROOT:-$HOME/.local/share/Steam/steamapps/common/Battlefield 3}/Data/layout.toc"
if [[ -x "$s/bin/dotnet/dotnet" ]]; then
    exec "$s/bin/dotnet/dotnet" "$out/Test.dll" "$m" "$@"
fi
if [[ -n ${BF3_WINE:-} ]]; then
    win_managed="Z:${m//\//\\}"
    export BF3_TOC="Z:${BF3_TOC//\//\\}"
    exec "$BF3_WINE" "$s/bin/dotnet/dotnet.exe" "$out/Test.dll" "$win_managed" "$@"
fi
echo "Compiled against the Windows SDK. Set BF3_WINE to the Wine executable to run the tests." >&2
