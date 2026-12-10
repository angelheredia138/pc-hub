#!/usr/bin/env bash
#
# setup-phone.sh
# iPhone text popups on the Pi, over Bluetooth.
#
# Installs ancs4linux (https://github.com/pzmarzly/ancs4linux), which talks to the iPhone
# with Apple Notification Center Service, the same protocol smartwatches use, plus
# phone-bridge.py, which hands each notification to the backend. Everything starts at
# boot.
#
# Run from the deployed app folder, with sudo:
#   cd ~/pc-hub && sudo bash setup-phone.sh
#
# Then pair the phone once (see the end of this script's output), set
# Phone:Enabled to true in appsettings.Production.json, and reboot.
#
set -euo pipefail

if [ "$(id -u)" -ne 0 ]; then
    echo "Run this with sudo: sudo bash $0" >&2
    exit 1
fi

APP_USER="${SUDO_USER:-}"
if [ -z "$APP_USER" ] || [ "$APP_USER" = root ]; then
    echo "Run this with sudo from your own user, not as root directly." >&2
    exit 1
fi

APP_DIR="$(cd "$(dirname "$0")" && pwd)"
PREFIX=/opt/ancs4linux
SRC="$PREFIX/src"
VENV="$PREFIX/venv"

# Pinned to the commit that was reviewed. Update deliberately, after reading the diff.
ANCS_REPO=https://github.com/pzmarzly/ancs4linux.git
ANCS_COMMIT=a428bbd

step() { echo "==> $*"; }

step "Installing packages"
apt-get install -y -qq git bluez python3-venv python3-gi >/dev/null

step "Fetching ancs4linux at $ANCS_COMMIT"
if [ ! -d "$SRC/.git" ]; then
    mkdir -p "$PREFIX"
    git clone -q "$ANCS_REPO" "$SRC"
fi
git -C "$SRC" fetch -q origin
git -C "$SRC" checkout -q -f "$ANCS_COMMIT"

# ancs4linux shows each notification under (a random per-connection offset + the phone's
# id), but announces dismissals under the phone's bare id, so a dismissal never names
# the notification it ends: a popup stays up and the missed-texts badge never drops when
# the text is read on the phone. Give dismissals the same offset. (Re-applied on every
# run; the checkout above starts from clean source.)
step "Patching ancs4linux dismissal ids"
DEVICE_COMM="$SRC/ancs4linux/observer/device_comm.py"
sed -i 's/emit_dismiss_notification(notification\.id)/emit_dismiss_notification((self.id + notification.id) % UINT_MAX)/' "$DEVICE_COMM"
grep -q 'emit_dismiss_notification((self.id + notification.id) % UINT_MAX)' "$DEVICE_COMM" \
    || { echo "Could not patch $DEVICE_COMM; has ancs4linux changed?" >&2; exit 1; }

# ANCS gives every notification a category (1 = incoming call, 2 = missed call, ...) but
# ancs4linux drops it, so a ringing phone looked like any other app's notification. Keep
# each notification's category and pass it on as "category_id" in ShowNotification.
step "Patching ancs4linux to pass on categories"
python3 - "$SRC/ancs4linux" <<'PY'
import pathlib
import sys

root = pathlib.Path(sys.argv[1])


def patch(path: str, old: str, new: str) -> None:
    file = root / path
    text = file.read_text()
    if text.count(old) != 1:
        sys.exit(f"Could not patch {file}; has ancs4linux changed?")
    file.write_text(text.replace(old, new))


patch("common/apis.py",
      "    negative_action: Optional[str]\n",
      "    negative_action: Optional[str]\n    category_id: int = 0\n")
patch("observer/device_comm.py",
      "        self.known_app_names: Dict[str, str] = dict()\n",
      "        self.known_app_names: Dict[str, str] = dict()\n"
      "        self.categories: Dict[int, int] = dict()\n")
patch("observer/device_comm.py",
      "        notification = Notification.parse(changes[\"Value\"].unpack())\n",
      "        notification = Notification.parse(changes[\"Value\"].unpack())\n"
      "        self.categories[notification.id] = bytearray(changes[\"Value\"].unpack())[2]\n")
patch("observer/device_comm.py",
      "                negative_action=attrs.negative_action,\n",
      "                negative_action=attrs.negative_action,\n"
      "                category_id=self.categories.get(attrs.id, 0),\n")
PY

# ancs4linux asks the phone for a notification's title and message but not its
# subtitle, which is where iOS puts a group chat's name (title "Iris", subtitle "Family",
# message "on my way"). Ask for it too and pass it on as "subtitle" in ShowNotification.
# The phone answers attributes in the order asked, so the parser reads it between the
# title and the message.
step "Patching ancs4linux to pass on subtitles"
python3 - "$SRC/ancs4linux" <<'PY'
import pathlib
import sys

root = pathlib.Path(sys.argv[1])


def patch(path: str, old: str, new: str) -> None:
    file = root / path
    text = file.read_text()
    if text.count(old) != 1:
        sys.exit(f"Could not patch {file}; has ancs4linux changed?")
    file.write_text(text.replace(old, new))


patch("observer/ancs/builders.py",
      '"<BIBBHBH",\n',
      '"<BIBBHBHBH",\n')
patch("observer/ancs/builders.py",
      "            NotificationAttributeID.Title,\n            USHORT_MAX,\n",
      "            NotificationAttributeID.Title,\n            USHORT_MAX,\n"
      "            NotificationAttributeID.Subtitle,\n            USHORT_MAX,\n")
patch("observer/ancs/parsers.py",
      "    title: str\n",
      "    title: str\n    subtitle: str\n")
patch("observer/ancs/parsers.py",
      "        title, msg = parse_string(msg)\n",
      "        title, msg = parse_string(msg)\n        subtitle, msg = parse_string(msg)\n")
patch("observer/ancs/parsers.py",
      "            title=title,\n",
      "            title=title,\n            subtitle=subtitle,\n")
patch("common/apis.py",
      "    category_id: int = 0\n",
      "    category_id: int = 0\n    subtitle: str = \"\"\n")
patch("observer/device_comm.py",
      "                category_id=self.categories.get(attrs.id, 0),\n",
      "                category_id=self.categories.get(attrs.id, 0),\n"
      "                subtitle=attrs.subtitle,\n")
PY

# ancs4linux asks for PyGObject 3.50, which needs a newer GLib than Debian 12 has. The
# Pi's own PyGObject (3.42) runs it fine, so the virtualenv reuses it and the package is
# installed without its pinned dependencies.
step "Installing ancs4linux into $VENV"
if [ ! -x "$VENV/bin/python" ]; then
    python3 -m venv --system-site-packages "$VENV"
fi
"$VENV/bin/pip" install -q --no-deps --upgrade --force-reinstall "$SRC"
"$VENV/bin/pip" install -q "dasbus>=1.7,<2" "typer>=0.15,<1"
ln -sfn "$VENV/bin/ancs4linux-ctl" /usr/local/bin/ancs4linux-ctl

step "Installing D-Bus policy"
groupadd -f ancs4linux
# The hub's "Pair a new phone" button runs ancs4linux-ctl as the app's user; the policy
# admits the ancs4linux group. Takes effect when the hub's service next starts.
usermod -aG ancs4linux "$APP_USER"
install -m 644 "$SRC/autorun/ancs4linux-observer.xml" /etc/dbus-1/system.d/ancs4linux-observer.conf
install -m 644 "$SRC/autorun/ancs4linux-advertising.xml" /etc/dbus-1/system.d/ancs4linux-advertising.conf
systemctl reload dbus.service

# The adapter must come up powered at boot, or the phone has nothing to reconnect to.
step "Configuring Bluetooth"
MAIN_CONF=/etc/bluetooth/main.conf
if grep -qE '^\s*#?\s*AutoEnable\s*=' "$MAIN_CONF"; then
    sed -i -E 's/^\s*#?\s*AutoEnable\s*=.*/AutoEnable=true/' "$MAIN_CONF"
else
    printf '\n[Policy]\nAutoEnable=true\n' >> "$MAIN_CONF"
fi

# Dual mode (classic + LE). Notifications travel over LE, but in LE-only mode the iPhone
# neither reconnects by itself nor connects when tapped in Settings.
if grep -qE '^\s*#?\s*ControllerMode\s*=' "$MAIN_CONF"; then
    sed -i -E 's/^\s*#?\s*ControllerMode\s*=.*/ControllerMode = dual/' "$MAIN_CONF"
fi

# No Bluetooth audio. The Pi has no speaker, and with audio profiles on, the paired iPhone
# connects as if to a headset and routes its sounds (alarms, media, calls) to the Pi.
step "Turning off Bluetooth audio"
WP_DIR="/home/$APP_USER/.config/wireplumber/bluetooth.lua.d"
install -d -o "$APP_USER" -g "$APP_USER" "/home/$APP_USER/.config/wireplumber" "$WP_DIR"
cat > "$WP_DIR/80-pc-hub-no-bt-audio.lua" <<'EOF'
-- PC Hub: no Bluetooth audio. The Pi has no speaker, and with audio on, the paired
-- iPhone connects as if to a headset and routes its sounds here.
bluez_monitor.enabled = false
EOF
chown "$APP_USER:$APP_USER" "$WP_DIR/80-pc-hub-no-bt-audio.lua"

# After a boot the adapter is powered but not connectable, so the paired iPhone cannot
# reconnect. Once connectable, it reconnects by itself within seconds.
step "Keeping Bluetooth connectable at boot"
cat > /etc/systemd/system/pc-hub-bt-connectable.service <<'EOF'
[Unit]
Description=PC Hub: keep Bluetooth connectable so the paired iPhone can reconnect
After=bluetooth.service ancs4linux-advertising.service
Requires=bluetooth.service

[Service]
Type=oneshot
ExecStartPre=/bin/sleep 3
ExecStart=/usr/bin/btmgmt connectable on

[Install]
WantedBy=multi-user.target
EOF

# The observer can miss the phone reconnecting and then never ask for notifications
# again. The watchdog checks BlueZ and restarts the observer when that happens.
step "Installing the notification watchdog"
install -m 755 "$APP_DIR/ancs-watchdog.sh" /usr/local/bin/pc-hub-ancs-watchdog
cat > /etc/systemd/system/ancs-watchdog.service <<'EOF'
[Unit]
Description=PC Hub: re-subscribe to iPhone notifications after a missed reconnect
After=bluetooth.service ancs4linux-observer.service
Wants=ancs4linux-observer.service

[Service]
Type=simple
ExecStart=/usr/local/bin/pc-hub-ancs-watchdog
Restart=always
RestartSec=10

[Install]
WantedBy=multi-user.target
EOF

step "Installing services"
install -m 644 "$SRC/autorun/ancs4linux-observer.service" /etc/systemd/system/ancs4linux-observer.service
install -m 644 "$SRC/autorun/ancs4linux-advertising.service" /etc/systemd/system/ancs4linux-advertising.service
sed -e "s|__APP_USER__|$APP_USER|g" -e "s|__APP_DIR__|$APP_DIR|g" \
    "$APP_DIR/phone-bridge.service" > /etc/systemd/system/phone-bridge.service
chmod 644 /etc/systemd/system/phone-bridge.service

systemctl daemon-reload
systemctl enable -q ancs4linux-observer.service ancs4linux-advertising.service phone-bridge.service pc-hub-bt-connectable.service ancs-watchdog.service
systemctl restart ancs4linux-observer.service ancs4linux-advertising.service phone-bridge.service ancs-watchdog.service

echo ""
echo "==> Done. Services:"
systemctl --no-pager --lines=0 status ancs4linux-observer ancs4linux-advertising phone-bridge ancs-watchdog | grep -E '●|Active:' || true

HCI=$(ancs4linux-ctl get-all-hci | python3 -c 'import json,sys; print(json.load(sys.stdin)[0])')
echo ""
echo "To pair a phone: Settings > Phone > Pair a new phone on the hub (hold the clock"
echo "to open Settings). Or by hand:"
echo "  sudo ancs4linux-ctl enable-advertising --hci-address $HCI --name \"PC Hub\""
echo "  On the iPhone: Settings > Bluetooth > PC Hub, then allow notifications."
echo "  sudo ancs4linux-ctl disable-advertising --hci-address $HCI"
echo ""
echo "Then set Phone:Enabled to true in appsettings.Production.json and reboot the Pi:"
echo "  sudo reboot"
echo "A reboot rather than service restarts: restarting bluetoothd under a live"
echo "connection has left the Bluetooth stack unable to be found until the next boot."
