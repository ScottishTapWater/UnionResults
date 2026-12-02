#!/usr/bin/env bash
set -euo pipefail
version="${1:?Supply the package version}"
packages=(artifacts/packages/*.nupkg)
test "${#packages[@]}" -eq 4
for id in UnionResults UnionResults.Json UnionResults.Http UnionResults.Json.Analyser; do
  package="artifacts/packages/$id.$version.nupkg"
  entries="$(unzip -Z1 "$package")"
  grep -Fx README.md <<< "$entries"
  if [[ "$id" = UnionResults.Json.Analyser ]]; then
    expected="$(printf '%s\n' analyzers/dotnet/cs/UnionResults.Json.{Analyser,CodeFixes}.dll)"
  else
    expected="lib/net11.0/$id.dll"
  fi
  diff -u <(printf '%s\n' "$expected") <(grep '\.dll$' <<< "$entries" | sort)
  nuspec="$(unzip -p "$package" "$id.nuspec")"
  dependencies="$(sed -n 's/.*<dependency id="\([^"]*\)".*/\1/p' <<< "$nuspec")"
  case "$id" in
    UnionResults) test "$dependencies" = UnionResults.Json ;;
    UnionResults.Http) test "$dependencies" = UnionResults ;;
    *) test -z "$dependencies" ;;
  esac
done
