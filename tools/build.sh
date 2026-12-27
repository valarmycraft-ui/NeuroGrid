#!/usr/bin/env bash
set -euo pipefail

# Bereitet NeuroGrid für Linux vor und baut den StandaloneLinux64-Player.
# Aufruf: tools/build.sh [Ausgabepfad]
# Umgebung: UNITY (Pfad zur Unity-Binary), NEUROGRID_OUT (optionaler Ausgabepfad)

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$(cd "$SCRIPT_DIR/.." && pwd)"
OUT="${1:-${NEUROGRID_OUT:-$PROJECT/Builds/NeuroGrid-Linux/NeuroGrid}}"

VERSION="$(grep -oE 'm_EditorVersion: [^[:space:]]+' "$PROJECT/ProjectSettings/ProjectVersion.txt" | awk '{print $2}')"
UNITY_BIN="${UNITY:-$HOME/Unity/Hub/Editor/$VERSION/Editor/Unity}"

if [[ ! -x "$UNITY_BIN" ]]; then
  echo "Unity $VERSION fehlt oder ist nicht ausführbar: $UNITY_BIN" >&2
  echo "Setze die Umgebungsvariable UNITY auf den Pfad der Unity-Binary." >&2
  exit 1
fi

if [[ ! -d "$(dirname "$UNITY_BIN")/Data/PlaybackEngines/LinuxStandaloneSupport" ]]; then
  echo "LinuxStandaloneSupport fehlt neben $UNITY_BIN" >&2
  exit 1
fi

mkdir -p "$PROJECT/Logs" "$(dirname "$OUT")"
OUT="$(realpath -m "$OUT")"
export NEUROGRID_OUT="$OUT"

invoke_unity() {
  local name="$1"
  shift
  local log="$PROJECT/Logs/$name.log"
  echo "$name ..."
  set +e
  "$UNITY_BIN" -batchmode -nographics -projectPath "$PROJECT" -buildTarget Linux64 -logFile "$log" "$@"
  local code=$?
  set -e
  if [[ $code -eq 0 ]]; then
    return 0
  fi
  grep -E 'error CS|Exception:|Shader error|Error building|another Unity instance|No valid Unity Editor license|license' "$log" | sort -u | head -n 30 >&2 || true
  echo "Unity ist gescheitert ($code). Einzelheiten: $log" >&2
  exit "$code"
}

invoke_unity PrepareLinux -quit -executeMethod NeuroGrid.Editor.AppBuild.PrepareLinux
invoke_unity BuildLinux -quit -executeMethod NeuroGrid.Editor.AppBuild.BuildLinux

if [[ ! -f "$OUT" ]]; then
  echo "Build-Ausgabe fehlt: $OUT" >&2
  exit 1
fi

chmod +x "$OUT"
echo "Fertig: $OUT"
