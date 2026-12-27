#!/usr/bin/env bash
set -euo pipefail

# Erzeugt aus dem gebauten Linux-Programm eine einzelne AppImage-Datei:
# Release/NeuroGrid-x86_64.AppImage
# Zuerst tools/build.sh ausführen.

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$(cd "$SCRIPT_DIR/.." && pwd)"
SOURCE="${1:-$PROJECT/Builds/NeuroGrid-Linux}"
OUT="${2:-$PROJECT/Release/NeuroGrid-x86_64.AppImage}"

SOURCE="$(realpath -m "$SOURCE")"
OUT="$(realpath -m "$OUT")"

if [[ ! -x "$SOURCE/NeuroGrid" ]]; then
  echo "Bitte zuerst tools/build.sh ausführen (fehlt: $SOURCE/NeuroGrid)." >&2
  exit 1
fi

# Festgeschriebene Versionen und Prüfsummen (GitHub-Releases, AppImage/appimagetool & AppImage/type2-runtime).
APPIMAGETOOL_VER="1.9.1"
APPIMAGETOOL_URL="https://github.com/AppImage/appimagetool/releases/download/${APPIMAGETOOL_VER}/appimagetool-x86_64.AppImage"
APPIMAGETOOL_SHA256="ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0"

RUNTIME_VER="20251108"
RUNTIME_URL="https://github.com/AppImage/type2-runtime/releases/download/${RUNTIME_VER}/runtime-x86_64"
RUNTIME_SHA256="2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d"

TOOLS_CACHE="${NEUROGRID_APPIMAGE_TOOLS:-$PROJECT/Logs/AppImageTools}"
APPIMAGETOOL="$TOOLS_CACHE/appimagetool-${APPIMAGETOOL_VER}-x86_64.AppImage"
RUNTIME="$TOOLS_CACHE/runtime-${RUNTIME_VER}-x86_64"

mkdir -p "$TOOLS_CACHE" "$(dirname "$OUT")"

fetch_verified() {
  local url="$1" dest="$2" expected_sha="$3"
  if [[ -f "$dest" ]]; then
    local actual_sha
    actual_sha="$(sha256sum "$dest" | awk '{print $1}')"
    if [[ "$actual_sha" == "$expected_sha" ]]; then
      return 0
    fi
    echo "Prüfsumme passt nicht, lade neu: $dest" >&2
    rm -f "$dest"
  fi
  echo "Lade $(basename "$dest") ..."
  curl -fSL --retry 3 -o "$dest.part" "$url"
  local actual_sha
  actual_sha="$(sha256sum "$dest.part" | awk '{print $1}')"
  if [[ "$actual_sha" != "$expected_sha" ]]; then
    rm -f "$dest.part"
    echo "Prüfsummen-Fehler für $url: erwartet $expected_sha, erhalten $actual_sha" >&2
    exit 1
  fi
  mv "$dest.part" "$dest"
}

fetch_verified "$APPIMAGETOOL_URL" "$APPIMAGETOOL" "$APPIMAGETOOL_SHA256"
fetch_verified "$RUNTIME_URL" "$RUNTIME" "$RUNTIME_SHA256"
chmod +x "$APPIMAGETOOL"

APPDIR="$PROJECT/Logs/AppDir"
rm -rf "$APPDIR"
mkdir -p "$APPDIR/usr/bin"

cp -a "$SOURCE/." "$APPDIR/usr/bin/"
chmod +x "$APPDIR/usr/bin/NeuroGrid"

# Sicherstellen, dass keine glibc-, Grafiktreiber-, Vulkan- oder OpenGL-Bibliotheken eingepackt werden.
FORBIDDEN="$(find "$APPDIR/usr/bin" -type f \( \
  -name 'libc.so*' -o -name 'libm.so*' -o -name 'libpthread.so*' -o -name 'libdl.so*' -o -name 'librt.so*' -o -name 'ld-linux*.so*' \
  -o -name 'libvulkan.so*' -o -name 'libGL.so*' -o -name 'libGLX*.so*' -o -name 'libEGL*.so*' -o -name 'libnvidia*.so*' -o -name 'libdrm*.so*' \
  \))"
if [[ -n "$FORBIDDEN" ]]; then
  echo "Warnung/Fehler: Systembibliotheken dürfen nicht im AppImage landen:" >&2
  echo "$FORBIDDEN" >&2
  exit 1
fi

# Lizenzen zusammenstellen (wie tools/pack.ps1, ohne fehlende XR-Bibliotheken zu erzwingen).
LICENSES="$APPDIR/Lizenzen.txt"
python3 - "$PROJECT" "$LICENSES" <<'PY'
import glob, os, sys
project, out_path = sys.argv[1], sys.argv[2]
parts = [("Liberation Sans (Schrift)", os.path.join(project, "Assets", "TextMesh Pro", "Fonts", "LiberationSans - OFL.txt"))]
cache = os.path.join(project, "Library", "PackageCache")
for pkg in [
    "com.unity.inputsystem",
    "com.unity.nuget.newtonsoft-json",
    "com.unity.ugui",
    "com.unity.xr.core-utils",
    "com.unity.xr.legacyinputhelpers",
    "com.unity.xr.management",
    "com.unity.xr.openxr",
]:
    matches = sorted(glob.glob(os.path.join(cache, f"{pkg}@*")))
    if not matches:
        sys.exit(f"Paket fehlt: {pkg} (zuerst tools/build.sh ausführen)")
    folder = matches[0]
    for name in sorted(os.listdir(folder)):
        if name in ("LICENSE.md", "LICENSE.txt", "Third Party Notices.md", "Third Party Notices.txt"):
            parts.append((f"{pkg} - {os.path.splitext(name)[0]}", os.path.join(folder, name)))
parts.append(("Mono", os.path.join(project, "installer", "Mono-Lizenz.txt")))
parts.append(("Apache License 2.0", os.path.join(project, "installer", "Apache-2.0.txt")))

lines = [
    "NeuroGrid enthält Bestandteile anderer Hersteller. Hier stehen deren Lizenzen.",
    "Erstellt mit Unity. Unity ist eine Marke von Unity Technologies.",
]
for title, path in parts:
    if not os.path.isfile(path):
        sys.exit(f"Lizenz fehlt: {path}")
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        body = f.read().replace("\r\n", "\n")
    lines.extend(["", "=" * 70, title, "=" * 70, "", body])

with open(out_path, "w", encoding="utf-8") as f:
    f.write("\n".join(lines) + "\n")
PY

cp "$PROJECT/Assets/NeuroGrid/App/AppIcon.png" "$APPDIR/neurogrid.png"
ln -sf neurogrid.png "$APPDIR/.DirIcon"

cat > "$APPDIR/neurogrid.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=NeuroGrid
Comment=Räumlicher Dateimanager
Exec=AppRun %F
Icon=neurogrid
Categories=System;FileManager;
Terminal=false
EOF

cat > "$APPDIR/AppRun" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
HERE="$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")"
BASE_DIR="${OWD:-$PWD}"

# Relative Pfadargumente beziehen sich auf $OWD (nicht auf das eingehängte AppDir).
# Was auf eine Unity-Option mit Wert folgt, gehört zu ihr. Dieselbe Liste steht in Core/Linux.Start.cs (StartArguments).
args=()
is_value=""
for arg in "$@"; do
  if [[ -n "$is_value" ]]; then
    args+=("$arg")
    is_value=""
    continue
  fi
  case "${arg,,}" in
    -logfile|-screen-width|-screen-height|-screen-fullscreen|-screen-quality|-monitor|-job-worker-count|-force-device-index|-profiler-log-file|-profiler-maxusedmemory) is_value=1 ;;
  esac
  if [[ "$arg" == "-"* || "$arg" == /* || -z "$arg" ]]; then
    args+=("$arg")
  elif [[ -e "$BASE_DIR/$arg" ]]; then
    args+=("$(readlink -f -- "$BASE_DIR/$arg")")
  else
    args+=("$arg")
  fi
done

if [[ -n "${LD_LIBRARY_PATH+x}" ]]; then
  export NEUROGRID_ORIG_LD_LIBRARY_PATH="$LD_LIBRARY_PATH"
fi
# Workaround for NVIDIA + Wayland + Vulkan explicit sync error (wp_linux_drm_syncobj_manager_v1: surface already exists).
if [[ -n "${WAYLAND_DISPLAY:-}" && -e /dev/nvidia0 && -z "${__NV_DISABLE_EXPLICIT_SYNC+x}" ]]; then
  export __NV_DISABLE_EXPLICIT_SYNC=1
  # NeuroGrid entfernt beides wieder für Programme, die es startet.
  export NEUROGRID_SET_NV_SYNC=1
fi
export NEUROGRID_APPIMAGE_ENV="1"
exec "$HERE/usr/bin/NeuroGrid" "${args[@]}"
EOF
chmod +x "$APPDIR/AppRun"

echo "Packe AppImage mit appimagetool ${APPIMAGETOOL_VER} und runtime ${RUNTIME_VER} ..."
rm -f "$OUT"
ARCH=x86_64 "$APPIMAGETOOL" --appimage-extract-and-run --runtime-file "$RUNTIME" --no-appstream "$APPDIR" "$OUT"
chmod +x "$OUT"

SIZE_MB="$(du -m "$OUT" | awk '{print $1}')"
echo "Fertig: $OUT (${SIZE_MB} MB)"
