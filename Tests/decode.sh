#!/usr/bin/env bash
set -eu
cd "$(dirname "$0")/.."
probe=(dotnet Probe/bin/Debug/net10.0/Probe.dll decode "${BF3_ROOT:?Set BF3_ROOT}")
mesh=objects/litter_01/litter_01_mesh
result=$("${probe[@]}" mesh "$mesh")
grep -E '293 vertices, 256 triangles' <<< "$result"
status=0
result=$("${probe[@]}" texture missing/name "$mesh" textures/white 2>&1) || status=$?
test "$status" = 1
grep -F "No resource named 'missing/name'" <<< "$result"
grep -F "Expected DxTexture" <<< "$result"
grep -F 'textures/white: 4x4, 3 mips, 152 DDS bytes' <<< "$result"
