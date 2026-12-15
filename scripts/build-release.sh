#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT_PATH="${ROOT_DIR}/src/Jellyfin.Plugin.Renamer/Jellyfin.Plugin.Renamer.csproj"
MANIFEST_PATH="${ROOT_DIR}/manifest.json"
OUT_DIR="${ROOT_DIR}/dist"

VERSION="1.0.3.0"
TARGET_ABI="10.10.0.0"
REPO_SLUG="${GITHUB_REPOSITORY:-Andrei-Home/Jellyfin.Plugin.Renamer}"
CHANGELOG="Automated release build."
UPDATE_MANIFEST=0

while [[ $# -gt 0 ]]; do
  case "$1" in
    --version)
      VERSION="$2"
      shift 2
      ;;
    --target-abi)
      TARGET_ABI="$2"
      shift 2
      ;;
    --repo)
      REPO_SLUG="$2"
      shift 2
      ;;
    --changelog)
      CHANGELOG="$2"
      shift 2
      ;;
    --out-dir)
      OUT_DIR="$2"
      shift 2
      ;;
    --update-manifest)
      UPDATE_MANIFEST=1
      shift
      ;;
    *)
      echo "Unknown option: $1" >&2
      exit 1
      ;;
  esac
done

PUBLISH_DIR="${OUT_DIR}/publish"
STAGE_DIR="${OUT_DIR}/stage"
ZIP_NAME="jellyfin-plugin-renamer_${VERSION}.zip"
ZIP_PATH="${OUT_DIR}/${ZIP_NAME}"
CHECKSUM_PATH="${ZIP_PATH}.sha256"
TIMESTAMP_UTC="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"

rm -rf "${PUBLISH_DIR}" "${STAGE_DIR}"
mkdir -p "${PUBLISH_DIR}" "${STAGE_DIR}" "${OUT_DIR}"

echo "==> Publishing Jellyfin.Plugin.Renamer v${VERSION} (Release, net10.0)..."
dotnet publish "${PROJECT_PATH}" \
  -c Release \
  -o "${PUBLISH_DIR}" \
  -p:Version="${VERSION}" \
  -p:AssemblyVersion="${VERSION}" \
  -p:FileVersion="${VERSION}" \
  --nologo \
  -v quiet

# Copy only the plugin assembly and its embedded SQLite runtime dependencies (excluding host Jellyfin assemblies)
cp "${PUBLISH_DIR}/Jellyfin.Plugin.Renamer.dll" "${STAGE_DIR}/"
for dep in "${PUBLISH_DIR}"/Microsoft.Data.Sqlite*.dll "${PUBLISH_DIR}"/SQLitePCLRaw*.dll; do
  if [[ -f "${dep}" ]]; then
    cp "${dep}" "${STAGE_DIR}/"
  fi
done
if [[ -d "${PUBLISH_DIR}/runtimes" ]]; then
  cp -R "${PUBLISH_DIR}/runtimes" "${STAGE_DIR}/runtimes"
fi

cat > "${STAGE_DIR}/meta.json" <<EOF
{
  "guid": "b4d1b82f-87d2-4302-8e12-881b8bb13890",
  "name": "Library Renamer",
  "description": "Standardizes, reorganizes, and renames media files and sidecars based on library metadata.",
  "overview": "Metadata-driven media file, folder, and sidecar renamer with dry-run diffing and SQLite rollback journaling.",
  "owner": "Andrei-Home",
  "category": "General",
  "version": "${VERSION}",
  "targetAbi": "${TARGET_ABI}",
  "timestamp": "${TIMESTAMP_UTC}",
  "status": "Active",
  "autoUpdate": true,
  "assemblies": [
    "Jellyfin.Plugin.Renamer.dll"
  ]
}
EOF

echo "==> Creating release archive ${ZIP_PATH}..."
python3 - "${STAGE_DIR}" "${ZIP_PATH}" <<'PY'
import os, sys, zipfile

stage_dir, zip_path = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
    for root, _, files in sorted(os.walk(stage_dir)):
        for file in sorted(files):
            full = os.path.join(root, file)
            rel = os.path.relpath(full, stage_dir)
            zf.write(full, rel)
PY

SHA256_SUM="$(sha256sum "${ZIP_PATH}" | awk '{print $1}')"
MD5_SUM="$(md5sum "${ZIP_PATH}" | awk '{print $1}')"
echo "${SHA256_SUM}  ${ZIP_NAME}" > "${CHECKSUM_PATH}"

echo "==> Package ready: ${ZIP_PATH}"
echo "==> SHA-256: ${SHA256_SUM}"
echo "==> Jellyfin manifest checksum (MD5): ${MD5_SUM}"

if [[ "${UPDATE_MANIFEST}" -eq 1 ]]; then
  SOURCE_URL="https://github.com/${REPO_SLUG}/releases/download/v${VERSION}/${ZIP_NAME}"
  echo "==> Updating ${MANIFEST_PATH} for v${VERSION}..."
  python3 - "${MANIFEST_PATH}" "${VERSION}" "${TARGET_ABI}" "${SOURCE_URL}" "${MD5_SUM}" "${TIMESTAMP_UTC}" "${CHANGELOG}" <<'PY'
import json, sys

manifest_path, version, target_abi, source_url, checksum, timestamp, changelog = sys.argv[1:8]
with open(manifest_path, "r", encoding="utf-8") as f:
    manifest = json.load(f)

plugin_entry = manifest[0]
versions = [v for v in plugin_entry.get("versions", []) if v.get("version") != version]
versions.insert(0, {
    "version": version,
    "changelog": changelog,
    "targetAbi": target_abi,
    "sourceUrl": source_url,
    "checksum": checksum,
    "timestamp": timestamp
})
plugin_entry["versions"] = versions

with open(manifest_path, "w", encoding="utf-8") as f:
    json.dump(manifest, f, indent=2)
    f.write("\n")
PY
fi

rm -rf "${PUBLISH_DIR}" "${STAGE_DIR}"
