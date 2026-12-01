#!/usr/bin/env bash
# Sync the vendored DataTable CodeGen tool (this directory) from its upstream
# source in the CycloneGames.DataTable package, then run the tool self-tests.
#
# Usage:
#   sync_from_upstream.sh                 # fetch the commit pinned in GameJam/Packages/manifest.json
#   sync_from_upstream.sh --commit <sha>  # fetch an explicit UnityStarter commit from GitHub
#   sync_from_upstream.sh --local <dir>   # copy from a local UnityStarter checkout
#                                         #   <dir> = .../CycloneGames.DataTable or its Tools~/CodeGen
#
# Requires: git bash / curl / tar (Windows 10+ ships all three with Git for Windows), .NET SDK 8+.
# After syncing, regenerate and verify:
#   DataTable/Luban/gen_code_bin_to_project_lazyload.sh generate --profile client
#   DataTable/Luban/gen_code_bin_to_project_lazyload.sh check    --profile client
set -euo pipefail

trap '[[ -n "${TMPDIR_SYNC:-}" ]] && rm -rf "$TMPDIR_SYNC"' EXIT

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
REPO_ROOT="$(cd -- "$SCRIPT_DIR/../.." && pwd -P)"
MANIFEST="$REPO_ROOT/GameJam/Packages/manifest.json"
PACKAGE_KEY='"com.cyclone-games.data-table"'

mode="${1:-}"
SRC=""

TMPDIR_SYNC=""

fetch_from_github() {
    local commit="$1"
    local repo_base path_prefix
    # Resolve the repo URL and in-repo package path from the manifest pin.
    local line
    line="$(grep -F "$PACKAGE_KEY" "$MANIFEST" | head -n 1)"
    if [[ -z "$line" ]]; then
        echo "[ERROR] $PACKAGE_KEY not found in $MANIFEST" >&2
        exit 1
    fi
    local url
    url="$(sed -n 's/.*": "\([^"]*\)".*/\1/p' <<<"$line")"
    repo_base="${url%%.git*}"          # https://github.com/<owner>/<repo>
    path_prefix="$(sed -n 's/.*?path=\([^#]*\).*/\1/p' <<<"$line")"  # UnityStarter/.../CycloneGames.DataTable

    TMPDIR_SYNC="$(mktemp -d)"
    # Some environments (Git Bash sandboxes) return a Windows drive-letter path;
    # normalize so GNU tar and rm see a POSIX path.
    if command -v cygpath >/dev/null 2>&1; then
        TMPDIR_SYNC="$(cygpath -u "$TMPDIR_SYNC")"
    fi
    echo "[sync] Downloading $repo_base @ $commit"
    curl -fsSL "$repo_base/archive/$commit.tar.gz" -o "$TMPDIR_SYNC/src.tar.gz"
    # Extract with a relative path inside a subshell: Git Bash's GNU tar treats
    # "X:" in an absolute Windows path as a remote host spec and fails.
    ( cd "$TMPDIR_SYNC" && tar -xzf src.tar.gz )
    SRC="$(find "$TMPDIR_SYNC" -type d -path "*/$path_prefix/Tools~/CodeGen" | head -n 1)"
    if [[ -z "$SRC" ]]; then
        echo "[ERROR] Tools~/CodeGen not found in the $commit archive" >&2
        exit 1
    fi
    cp "$SRC"/*.cs "$SRC"/*.csproj "$SRC"/global.json "$SCRIPT_DIR"/
    rm -rf "$TMPDIR_SYNC"
    TMPDIR_SYNC=""
}

case "$mode" in
    "")
        commit="$(sed -n "s/.*$PACKAGE_KEY.*#\([0-9a-fA-F]\{40\}\).*/\1/p" "$MANIFEST" | head -n 1)"
        if [[ -z "$commit" ]]; then
            echo "[ERROR] Could not parse the pinned commit for $PACKAGE_KEY in $MANIFEST" >&2
            exit 1
        fi
        echo "[sync] Upstream pin from manifest: $commit"
        fetch_from_github "$commit"
        ;;
    --commit)
        [[ -n "${2:-}" ]] || { echo "[ERROR] --commit requires a SHA" >&2; exit 1; }
        fetch_from_github "$2"
        ;;
    --local)
        [[ -n "${2:-}" ]] || { echo "[ERROR] --local requires a directory" >&2; exit 1; }
        SRC="$2"
        [[ -d "$SRC/Tools~/CodeGen" ]] && SRC="$SRC/Tools~/CodeGen"
        [[ -f "$SRC/CycloneGames.DataTable.CodeGen.csproj" ]] || {
            echo "[ERROR] Not a CodeGen directory (no CycloneGames.DataTable.CodeGen.csproj): $SRC" >&2
            exit 1
        }
        cp "$SRC"/*.cs "$SRC"/*.csproj "$SRC"/global.json "$SCRIPT_DIR"/
        ;;
    *)
        echo "[ERROR] Unknown option: $mode (use none, --commit <sha>, or --local <dir>)" >&2
        exit 1
        ;;
esac

echo "[sync] Copied CodeGen sources from: $SRC"

# Self-test from the vendored directory so global.json applies.
cd "$SCRIPT_DIR"
dotnet run --project CycloneGames.DataTable.CodeGen.csproj --configuration Release --verbosity quiet -- --self-test

echo "[sync] Done. Review the diff, then regenerate and verify:"
echo "[sync]   DataTable/Luban/gen_code_bin_to_project_lazyload.sh generate --profile client"
echo "[sync]   DataTable/Luban/gen_code_bin_to_project_lazyload.sh check    --profile client"
