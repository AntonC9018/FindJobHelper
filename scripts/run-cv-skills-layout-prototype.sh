#!/usr/bin/env bash
set -euo pipefail

script_directory="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
repository_root="$(cd -- "$script_directory/.." && pwd)"
port="${1:-4173}"

printf 'CV skills layout prototype: http://localhost:%s/cv-skills-layout-prototype.html?variant=A\n' "$port"
exec python3 -m http.server "$port" \
    --bind 127.0.0.1 \
    --directory "$repository_root/src/FindJobHelper.Core/data"
