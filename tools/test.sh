#!/usr/bin/env bash
set -euo pipefail

# Führt die EditMode-Tests von NeuroGrid unter Linux in Unity aus.
# WICHTIG: XDG_CONFIG_HOME / XDG_DATA_HOME werden hier bewusst NICHT verändert,
# damit Unity seine Lizenz unter ~/.config/unity3d und ~/.local/share/unity3d findet.
# Die Tests selbst legen eigene isolierte Ordner unter ~/.cache/neurogrid-test-* an.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$(cd "$SCRIPT_DIR/.." && pwd)"
RESULTS="${1:-$PROJECT/Logs/Test.xml}"

VERSION="$(grep -oE 'm_EditorVersion: [^[:space:]]+' "$PROJECT/ProjectSettings/ProjectVersion.txt" | awk '{print $2}')"
UNITY_BIN="${UNITY:-$HOME/Unity/Hub/Editor/$VERSION/Editor/Unity}"

if [[ ! -x "$UNITY_BIN" ]]; then
  echo "Unity $VERSION fehlt oder ist nicht ausführbar: $UNITY_BIN" >&2
  echo "Setze die Umgebungsvariable UNITY auf den Pfad der Unity-Binary." >&2
  exit 1
fi

mkdir -p "$PROJECT/Logs" "$(dirname "$RESULTS")"
rm -f "$RESULTS"
LOG="$PROJECT/Logs/Test.log"

echo "Tests laufen ..."
set +e
"$UNITY_BIN" -batchmode -nographics -projectPath "$PROJECT" -buildTarget Linux64 -logFile "$LOG" \
  -runTests -testPlatform EditMode -testResults "$RESULTS"
UNITY_CODE=$?
set -e

if [[ ! -f "$RESULTS" ]]; then
  grep -E 'error CS|Exception:|another Unity instance|No valid Unity Editor license|license' "$LOG" | sort -u | head -n 30 >&2 || true
  echo "Keine Testergebnisse geschrieben ($UNITY_CODE). Einzelheiten: $LOG" >&2
  exit 1
fi

python3 - "$RESULTS" <<'PY'
import sys, xml.etree.ElementTree as ET
tree = ET.parse(sys.argv[1])
root = tree.getroot()
total = int(root.attrib.get("total", "0"))
passed = int(root.attrib.get("passed", "0"))
failed = int(root.attrib.get("failed", "0"))
skipped = int(root.attrib.get("skipped", "0"))
inconclusive = int(root.attrib.get("inconclusive", "0"))
print(f"{passed} von {total} Tests bestanden ({failed} fehlgeschlagen, {skipped} übersprungen, {inconclusive} unklar)")
for tc in root.iter("test-case"):
    res = tc.attrib.get("result")
    name = tc.attrib.get("fullname", tc.attrib.get("name", "?"))
    if res == "Failed":
        msg = tc.find("./failure/message")
        print(f"FEHLER {name}: {(msg.text or '').strip() if msg is not None else ''}")
    elif res == "Skipped":
        msg = tc.find("./reason/message")
        print(f"ÜBERSPRUNGEN {name}: {(msg.text or '').strip() if msg is not None else ''}")
sys.exit(1 if failed > 0 or inconclusive > 0 else 0)
PY
PY_CODE=$?

if [[ $PY_CODE -ne 0 ]]; then
  exit "$PY_CODE"
fi
if [[ $UNITY_CODE -ne 0 ]]; then
  echo "Unity endete mit Code $UNITY_CODE trotz bestandener Tests. Einzelheiten: $LOG" >&2
  exit "$UNITY_CODE"
fi
