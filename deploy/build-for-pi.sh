#!/usr/bin/env bash
#
# build-for-pi.sh
# Builds the frontend and .NET backend into a single deployable folder
# targeting Raspberry Pi (linux-arm64).
#
# Usage:
#   ./deploy/build-for-pi.sh                  # defaults to linux-arm64
#   ./deploy/build-for-pi.sh linux-arm        # for Pi 3 / armv7 (32-bit)
#
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
FRONTEND_DIR="$ROOT_DIR/frontend"
BACKEND_DIR="$ROOT_DIR/backend/src/PcHub.Api"
RUNTIME="${1:-linux-arm64}"
OUTPUT_DIR="$ROOT_DIR/publish"

echo "==> Building frontend..."
cd "$FRONTEND_DIR"
npm ci
# Build with no API base so fetch uses relative (same-origin) URLs
VITE_API_BASE_URL="" npm run build

echo "==> Copying frontend build to backend wwwroot..."
rm -rf "$BACKEND_DIR/wwwroot"
cp -r "$FRONTEND_DIR/dist" "$BACKEND_DIR/wwwroot"

echo "==> Publishing .NET backend for $RUNTIME..."
cd "$BACKEND_DIR"
dotnet publish -c Release -r "$RUNTIME" --self-contained true -o "$OUTPUT_DIR"

echo "==> Copying deploy scripts into publish folder..."
cp "$SCRIPT_DIR/setup-pi.sh" "$OUTPUT_DIR/setup-pi.sh"
cp "$SCRIPT_DIR/setup-discord.sh" "$OUTPUT_DIR/setup-discord.sh"
cp "$SCRIPT_DIR/setup-phone.sh" "$OUTPUT_DIR/setup-phone.sh"
cp "$SCRIPT_DIR/phone-bridge.py" "$OUTPUT_DIR/phone-bridge.py"
cp "$SCRIPT_DIR/phone-bridge.service" "$OUTPUT_DIR/phone-bridge.service"
cp "$SCRIPT_DIR/ancs-watchdog.sh" "$OUTPUT_DIR/ancs-watchdog.sh"
cp "$SCRIPT_DIR/pc-hub.service" "$OUTPUT_DIR/pc-hub.service" 2>/dev/null || true
cp "$SCRIPT_DIR/pc-hub-kiosk.desktop" "$OUTPUT_DIR/pc-hub-kiosk.desktop" 2>/dev/null || true

echo ""
echo "==> Done! Deployable output is in: $OUTPUT_DIR"
echo ""
echo "Next steps:"
echo "  1. Copy the publish folder to your Pi:"
echo "     scp -r $OUTPUT_DIR pi@<pi-ip>:~/pc-hub"
echo ""
echo "  2. On the Pi, edit appsettings.Production.json:"
echo "     - Set your Spotify ClientId and ClientSecret"
echo "     - Set RedirectUri to http://127.0.0.1:5000/callback"
echo ""
echo "     This exact URI must also be registered in the Spotify dashboard, and is"
echo "     the origin the kiosk browses. Spotify requires HTTPS for any non-loopback"
echo "     redirect URI, so a <pi-ip> address cannot be used."
echo ""
echo "  3. Run the setup script on the Pi:"
echo "     cd ~/pc-hub && sudo bash setup-pi.sh"
