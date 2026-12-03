#!/usr/bin/env sh
# SPDX-License-Identifier: GPL-2.0-only
# Copyright (C) 2026 Laurentiu Nitu (YO8CZO)
#
# Publishes self-contained aioc-k5-remote builds for Linux into artifacts/publish/<rid>.
# Usage: deploy/publish.sh [rid ...]   (default: linux-x64 linux-arm64)
# The TypeScript UI is compiled by the build itself (build/TypeScript.targets).
set -eu

root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
project="$root/src/AiocK5Remote.Server/AiocK5Remote.Server.csproj"

if [ "$#" -eq 0 ]; then
    set -- linux-x64 linux-arm64
fi

for rid in "$@"; do
    case "$rid" in
        linux-x64|linux-arm64) ;;
        *) echo "Unsupported runtime identifier: $rid (use linux-x64 or linux-arm64)" >&2; exit 2 ;;
    esac

    out="$root/artifacts/publish/$rid"
    echo "Publishing $rid -> $out"
    dotnet publish "$project" -c Release -r "$rid" --self-contained true -o "$out"

    for required in AiocK5Remote.Server wwwroot/js/app.js wwwroot/js/rx-worklet.js wwwroot/js/tx-worklet.js libSystem.IO.Ports.Native.so; do
        if [ ! -e "$out/$required" ]; then
            echo "Publish output for $rid is missing $required" >&2
            exit 1
        fi
    done
done

echo "Publish complete."
