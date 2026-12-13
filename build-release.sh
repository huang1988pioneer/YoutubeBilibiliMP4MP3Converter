#!/bin/zsh
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
cd "$ROOT"

# Use the user-local .NET SDK when dotnet is not on PATH (e.g. ~/.dotnet).
if ! command -v dotnet >/dev/null 2>&1; then
  for dir in "$HOME/.dotnet" /usr/local/share/dotnet; do
    if [ -x "$dir/dotnet" ]; then
      export DOTNET_ROOT="$dir"
      export PATH="$dir:$PATH"
      break
    fi
  done
fi
command -v dotnet >/dev/null 2>&1 || { echo "找不到 dotnet，請先安裝 .NET 8 SDK"; exit 1; }

VERSION="$(python3 - <<'PY'
import re, pathlib
text = pathlib.Path("YoutubeOrBilibiliMP3Converter.csproj").read_text()
match = re.search(r"<Version>([^<]+)</Version>", text)
print(match.group(1) if match else "0.0.0")
PY
)"
NAME="YoutubeOrBilibiliMP3Converter"
DIST="$ROOT/dist"
STAGE="$ROOT/release-staging"

rm -rf "$DIST" "$STAGE"
mkdir -p "$DIST" "$STAGE"

write_usage() {
  local dest="$1"
  local platform="$2"
  cat > "$dest" <<EOF
${NAME} ${VERSION}  (${platform})

第一次使用前需要 yt-dlp 與 ffmpeg。程式首頁會顯示「安裝配套工具」指引，
可按「一鍵安裝」（macOS / Windows），或自行執行：

  Windows:  winget install yt-dlp.yt-dlp Gyan.FFmpeg
  macOS:    brew install yt-dlp ffmpeg
  Linux:    請用發行版套件或官方二進位安裝 yt-dlp 與 ffmpeg

遇到 YouTube 403 時，可在錯誤畫面或「設定」按「更新 yt-dlp」。
EOF
}

publish_rid() {
  local rid="$1"
  local out="$STAGE/publish/$rid"
  echo "==> publish $rid"
  dotnet publish \
    -c Release \
    -r "$rid" \
    --self-contained true \
    -p:UsedAvaloniaProducts= \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -o "$out"
}

# Single-file build: one executable with the runtime and native libraries embedded.
publish_single() {
  local rid="$1"
  local out="$STAGE/single/$rid"
  # The compressed .NET 8 bundle can abort during TLS on macOS. Keep the
  # app self-contained and let the DMG compress the executable instead.
  local compress=true
  if [[ "$rid" == osx-* ]]; then
    compress=false
  fi
  echo "==> publish single-file $rid"
  dotnet publish \
    -c Release \
    -r "$rid" \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile="$compress" \
    -p:UsedAvaloniaProducts= \
    -p:DebugType=None \
    -p:DebugSymbols=false \
    -o "$out"
}

package_single_windows() {
  local rid="$1"
  local exe_name="${NAME}-v${VERSION}-${rid}.exe"
  cp "$STAGE/single/$rid/${NAME}.exe" "$DIST/$exe_name"
  echo "created $DIST/$exe_name"
}

package_single_linux() {
  local rid="$1"
  local bin_name="${NAME}-v${VERSION}-${rid}"
  cp "$STAGE/single/$rid/${NAME}" "$DIST/$bin_name"
  chmod +x "$DIST/$bin_name"
  echo "created $DIST/$bin_name"
}

# macOS disk image: .app (single-file executable inside) + Applications shortcut.
package_dmg() {
  local rid="$1"
  local dmg_name="${NAME}-v${VERSION}-${rid}.dmg"
  local root="$STAGE/dmg/$rid"
  local app="$root/${NAME}.app"
  rm -rf "$root"
  mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
  cp -R "$STAGE/single/$rid"/. "$app/Contents/MacOS/"
  find "$app/Contents/MacOS" -name "*.pdb" -delete
  cp "$ROOT/Info.plist" "$app/Contents/Info.plist"
  cp "$ROOT/Assets/AppIcon.icns" "$app/Contents/Resources/AppIcon.icns"
  chmod +x "$app/Contents/MacOS/${NAME}"
  codesign --force --deep --sign - "$app"
  codesign --verify --deep --strict "$app"
  python3 "$ROOT/tests/verify-macos-app.py" "$app" "$STAGE/publish/$rid"
  ln -s /Applications "$root/Applications"
  write_usage "$root/README.txt" "macOS"
  hdiutil create \
    -volname "${NAME} ${VERSION}" \
    -srcfolder "$root" \
    -fs HFS+ \
    -format UDZO \
    -ov \
    "$DIST/$dmg_name" >/dev/null
  unlink "$root/Applications"
  echo "created $DIST/$dmg_name"
}

package_windows() {
  local rid="$1"
  local zip_name="${NAME}-v${VERSION}-${rid}.zip"
  local src="$STAGE/publish/$rid"
  local pack="$STAGE/pack/$rid"
  rm -rf "$pack"
  mkdir -p "$pack"
  cp -R "$src"/. "$pack/"
  write_usage "$pack/README.txt" "Windows"
  (
    cd "$pack"
    zip -qry "$DIST/$zip_name" .
  )
  echo "created $DIST/$zip_name"
}

package_macos() {
  local rid="$1"
  local tar_name="${NAME}-v${VERSION}-${rid}.tar.gz"
  local src="$STAGE/publish/$rid"
  local app="$STAGE/pack/${rid}/${NAME}.app"
  rm -rf "$STAGE/pack/$rid"
  mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
  cp -R "$src"/. "$app/Contents/MacOS/"
  cp "$ROOT/Info.plist" "$app/Contents/Info.plist"
  cp "$ROOT/Assets/AppIcon.icns" "$app/Contents/Resources/AppIcon.icns"
  chmod +x "$app/Contents/MacOS/${NAME}"
  if command -v codesign >/dev/null 2>&1; then
    codesign --force --deep --sign - "$app" >/dev/null 2>&1 || true
  fi
  write_usage "$STAGE/pack/${rid}/README.txt" "macOS"
  tar -czf "$DIST/$tar_name" -C "$STAGE/pack/$rid" "${NAME}.app" README.txt
  echo "created $DIST/$tar_name"
  local zip_name="${NAME}-v${VERSION}-${rid}.zip"
  # The signature of each managed assembly is stored in macOS extended attributes.
  ditto -c -k --sequesterRsrc "$STAGE/pack/$rid" "$DIST/$zip_name"
  echo "created $DIST/$zip_name"
}

package_linux() {
  local rid="$1"
  local tar_name="${NAME}-v${VERSION}-${rid}.tar.gz"
  local src="$STAGE/publish/$rid"
  local pack="$STAGE/pack/$rid/${NAME}"
  rm -rf "$STAGE/pack/$rid"
  mkdir -p "$pack"
  cp -R "$src"/. "$pack/"
  chmod +x "$pack/${NAME}"
  write_usage "$pack/README.txt" "Linux"
  tar -czf "$DIST/$tar_name" -C "$STAGE/pack/$rid" "${NAME}"
  echo "created $DIST/$tar_name"
}

# Match previous GitHub releases: win-x64, osx-arm64, osx-x64, linux-x64
publish_rid win-x64
publish_rid osx-arm64
publish_rid osx-x64
publish_rid linux-x64

package_windows win-x64
package_macos osx-arm64
package_macos osx-x64
package_linux linux-x64

publish_single win-x64
publish_single osx-arm64
publish_single osx-x64
publish_single linux-x64

package_single_windows win-x64
package_single_linux linux-x64
package_dmg osx-arm64
package_dmg osx-x64

(
  cd "$DIST"
  shasum -a 256 *.zip *.tar.gz *.exe *.dmg "${NAME}-v${VERSION}-linux-x64" > SHA256SUMS.txt
)

echo
echo "Release ${VERSION} artifacts:"
ls -lh "$DIST"
echo
cat "$DIST/SHA256SUMS.txt"
