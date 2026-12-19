#!/usr/bin/env bash
# Performance experiment only. No proofs or Bazel cache are used by this path.
set -eu
if [[ $# != 2 ]]; then
    echo "Usage: bash build.sh /path/to/rattle/rattle /path/to/topology" >&2
    exit 2
fi
root=$1
out=$2
src=$(cd "$(dirname "$0")" && pwd)/src
lib=$root/library
"$root/build/rattle" build --unproved -O3 --threads 1 \
    --library-crates core,os,access,heap,global,alloc,std \
    --crate-name topology --output "$out" \
    "core=$lib/core/src/lib.rt" \
    "os=$lib/os/src/lib.rt,core" \
    "access=$lib/access/src/lib.rt,core,os" \
    "heap=$lib/heap/src/lib.rt,core,access,os" \
    "global=$lib/global/src/lib.rt,core" \
    "alloc=$lib/alloc/src/lib.rt,core,global" \
    "std=$lib/std/src/lib.rt,core,access,alloc,global,heap,os" \
    "topology=$src/main.rt,core,std"
