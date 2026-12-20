#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
export PATH="$HOME/.dotnet:$PATH"
bash Mount/build.sh --package
mkdir -p .artifacts/dist
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
mkdir "$out/BF3"
cp .artifacts/native/package.local.bf3.dll "$out/BF3/"
(cd "$out" && zip -9q sbox-bf3.zip BF3/package.local.bf3.dll)
mv "$out/sbox-bf3.zip" .artifacts/dist/
(cd .artifacts/dist && sha256sum sbox-bf3.zip > SHA256SUMS)
