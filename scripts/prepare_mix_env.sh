#!/bin/sh
set -eu

build_path="${MIX_BUILD_PATH:-_build}"
deps_hash_file="deps/.mix-inputs.sha"
build_fingerprint_file="${build_path}/.mix-build-fingerprint"
mix_env="${MIX_ENV:-dev}"

clear_directory() {
  directory="$1"
  mkdir -p "$directory"
  find "$directory" -mindepth 1 -maxdepth 1 -exec rm -rf {} +
}

clear_dependency_builds() {
  find deps -mindepth 2 -maxdepth 2 \( -type d -name _build -o -type d -name ebin \) -exec rm -rf {} +
}

deps_inputs_hash="$(cat mix.exs mix.lock | sha256sum | awk '{print $1}')"
toolchain_hash="$(
  {
    elixir --version
    uname -m
  } | sha256sum | awk '{print $1}'
)"
expected_build_fingerprint="$(
  printf 'deps=%s\ntoolchain=%s\nmix_env=%s\n' "$deps_inputs_hash" "$toolchain_hash" "$mix_env" \
    | sha256sum \
    | awk '{print $1}'
)"
current_deps_hash="$(cat "$deps_hash_file" 2>/dev/null || true)"
current_build_fingerprint="$(cat "$build_fingerprint_file" 2>/dev/null || true)"
needs_rebuild=0

if [ ! -d deps/phoenix ] || [ "$current_deps_hash" != "$deps_inputs_hash" ]; then
  mix deps.get
  mkdir -p "$(dirname "$deps_hash_file")"
  printf '%s' "$deps_inputs_hash" > "$deps_hash_file"
  needs_rebuild=1
fi

if [ "$current_build_fingerprint" != "$expected_build_fingerprint" ]; then
  needs_rebuild=1
fi

if [ "$needs_rebuild" -eq 1 ]; then
  clear_directory "$build_path"
  clear_dependency_builds
fi

mix deps.compile
mix compile
mkdir -p "$build_path"
printf '%s' "$expected_build_fingerprint" > "$build_fingerprint_file"
