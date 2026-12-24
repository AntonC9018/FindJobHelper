#!/usr/bin/env bash

set -euo pipefail

script_directory=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
repository_root=$(cd -- "$script_directory/.." && pwd)
tool_root="$repository_root/.tools"
texlive_root="$tool_root/texlive/2026"
font_root="$tool_root/fonts/liberation-fonts-2.1.5"

# NixOS provides TeX Live and fonts itself; there is no repository-local installation.
if [[ -e /etc/NIXOS ]]; then
  exec "$script_directory/setup-latex.sh" --check
fi

"$script_directory/setup-latex.sh" \
  --install-root "$texlive_root" \
  --font-root "$font_root"
