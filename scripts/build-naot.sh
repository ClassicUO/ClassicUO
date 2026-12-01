#!/bin/bash
set -euo pipefail

root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
if (( $# > 1 )); then echo "Usage: bash scripts/build-naot.sh [output directory]" >&2; exit 2; fi
output_directory="${1:-$root/bin/dist}"
case $(uname -s) in
  Linux) target="linux-x64" ;;
  Darwin) target="osx-x64" ;;
  MINGW* | CYGWIN*) target="win-x64" ;;
  *) echo "Unsupported platform" >&2; exit 1 ;;
esac

args=()
if [[ -n "${CLASSICUO_ARTIFACTS_PATH:-}" ]]; then
    args+=("--artifacts-path" "$CLASSICUO_ARTIFACTS_PATH" "-p:DirectoryBuildPropsPath=$root/scripts/isolated-build.props")
fi
dotnet publish "$root/src/ClassicUO.Bootstrap/src/ClassicUO.Bootstrap.csproj" -c Release -o "$output_directory" "${args[@]}"
dotnet publish "$root/src/ClassicUO.Client" -c Release -p:NativeLib=Shared -p:OutputType=Library -r "$target" -o "$output_directory" "${args[@]}"
if [[ "$target" == linux-x64 ]]; then
    cp -- "$root/scripts/prepare-linux.py" "$root/scripts/prepare-linux-manifest.json" "$output_directory/"
fi
