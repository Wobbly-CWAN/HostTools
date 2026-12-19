#!/usr/bin/env bash
# Builds Host Tools and its self-test, then runs the self-test once on the Windows laptop (the toolkit's laptop runner: lock,
# snapshot of the copy's saves and config, deploy, run, restore, real-saves check). Settings come from local.env at the repo root.
# Usage: HostToolsSelfTest/run.sh [eos|steam]   eos: Wobbly Life_EOS.exe (Crossplay, default); steam: Wobbly Life.exe
# The run hosts a real online game, friends-only, on the laptop's Steam account. It needs the owner's go (shared test slots).
set -eu
repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
[ -f "$repo/local.env" ] || { echo "Copy $repo/local.env.example to $repo/local.env and fill it in." >&2; exit 1; }
. "$repo/local.env"
case "${1:-eos}" in
  eos) exe="Wobbly Life_EOS.exe"; name=hosttools-eos ;;
  steam) exe="Wobbly Life.exe"; name=hosttools-steam ;;
  *) echo "usage: $0 [eos|steam]" >&2; exit 2 ;;
esac
feed="$repo/local-feed"
tk="${TK:-$feed/ModdingToolkit-v047-release.dll}"
kit="${KIT:-$feed/ModdingToolkit.Testing-v047.dll}"
# Host Tools builds against the toolkit release on nuget.org; TOOLKIT_DEV=<0.x.y-dev.stamp> uses a dev package from the local feed.
pkg=(); [ -n "${TOOLKIT_DEV:-}" ] && pkg=(-p:ToolkitVersion="$TOOLKIT_DEV" -p:RestoreConfigFile="$repo/NuGet.dev.Config")
: "${WINHOST:?set WINHOST in local.env}" "${GAME_REF_COPY:?set GAME_REF_COPY in local.env}" "${WIN_RUNNER:?set WIN_RUNNER in local.env}"

(cd "$repo" && dotnet build HostTools/HostTools.csproj -c Release ${pkg[@]+"${pkg[@]}"}) > /tmp/hosttools-build.log 2>&1 \
  || { echo "Host Tools build failed, see /tmp/hosttools-build.log" >&2; exit 1; }
(cd "$repo" && dotnet build HostToolsSelfTest/HostToolsSelfTest.csproj -c Release -p:WobblyLifeDir="$GAME_REF_COPY" -p:ToolkitDll="$tk" -p:KitDll="$kit") > /tmp/hosttools-selftest-build.log 2>&1 \
  || { echo "Self-test build failed, see /tmp/hosttools-selftest-build.log" >&2; exit 1; }

cd "$(dirname "$WIN_RUNNER")"
WINHOST="$WINHOST" TK="$tk" KIT="$kit" EXE="$exe" \
PLUGINS="HostTools=$repo/HostTools/bin/Release/net472/HostTools.dll" \
  "$WIN_RUNNER" "$name" "$repo/HostToolsSelfTest/bin/Release/net472/HostToolsSelfTest.dll" cwan.hosttools.selftest 1500
