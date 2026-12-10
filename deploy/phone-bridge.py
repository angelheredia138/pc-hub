#!/usr/bin/env python3
"""
phone-bridge.py

Relays iPhone notifications from ancs4linux, and the iPhone's battery level from BlueZ,
to the PC Hub backend.

ancs4linux-observer talks to the paired iPhone over Bluetooth (Apple Notification Center
Service) and announces each notification as a D-Bus signal on the system bus. This
script listens for those signals and posts them to the backend on the same Pi, which
filters them (Messages and calls, by default) and pushes them to the screen.

The battery comes from BlueZ itself: the iPhone offers the standard Battery Service to
the Pi over the same link, and BlueZ shows it as org.bluez.Battery1.Percentage on the
phone's device. The level is sent whenever BlueZ reports a change, and again every
minute so a restarted backend learns it quickly.

Uses only the Pi's own python3-gi, so it needs no virtualenv. Runs as the
phone-bridge systemd service; see setup-phone.sh.

The text of a notification is never logged.
"""
import json
import logging
import os
import urllib.error
import urllib.request

from gi.repository import Gio, GLib

BACKEND = os.environ.get("PHONE_BRIDGE_BACKEND", "http://127.0.0.1:5000")

# The well-known name ancs4linux-observer owns. Subscribing by this sender means only
# signals from the real observer are relayed, not ones any other process could emit
# with the same interface name.
OBSERVER = "ancs4linux.Observer"

BLUEZ = "org.bluez"
BATTERY = "org.bluez.Battery1"
DEVICE = "org.bluez.Device1"

# How often the battery level is re-sent even when nothing changed.
BATTERY_HEARTBEAT_SECONDS = 60

log = logging.getLogger("phone-bridge")


def post(path: str, payload: dict | None = None) -> None:
    """POSTs JSON to the backend. Failures are logged, never raised."""
    request = urllib.request.Request(
        BACKEND + path,
        data=json.dumps(payload or {}).encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    try:
        with urllib.request.urlopen(request, timeout=5) as response:
            response.read()
    except urllib.error.HTTPError as error:
        log.warning("Backend refused %s: HTTP %s", path, error.code)
    except (urllib.error.URLError, OSError) as error:
        log.warning("Could not reach the backend for %s: %s", path, error)


def on_signal(_connection, _sender, _path, _interface, signal, parameters) -> None:
    if signal == "ShowNotification":
        try:
            data = json.loads(parameters.unpack()[0])
            payload = {
                "id": int(data["id"]),
                "appId": str(data["app_id"]),
                "appName": str(data.get("app_name") or ""),
                "title": str(data.get("title") or ""),
                "body": str(data.get("body") or ""),
                # For a group text, the group's name; empty for a one-to-one text (and
                # without the setup-phone.sh patch).
                "subtitle": str(data.get("subtitle") or ""),
                # ANCS category: 1 is an incoming call, 2 a missed call (needs the
                # setup-phone.sh patch; 0 without it).
                "categoryId": int(data.get("category_id") or 0),
                # What the phone offers for it, such as "Accept" and "Decline" on a call.
                "positiveAction": data.get("positive_action"),
                "negativeAction": data.get("negative_action"),
                # The phone's Bluetooth object, which an action has to name.
                "deviceHandle": str(data.get("device_handle") or ""),
            }
        except (ValueError, KeyError, TypeError) as error:
            log.warning("Ignored a malformed notification: %s", error)
            return

        log.info("Notification %s from %s (category %s)", payload["id"], payload["appId"], payload["categoryId"])
        post("/api/phone/notifications", payload)

    elif signal == "DismissNotification":
        notification_id = int(parameters.unpack()[0])
        log.info("Dismissed %s", notification_id)
        post(f"/api/phone/notifications/{notification_id}/dismiss")


def phone_battery(bus: Gio.DBusConnection) -> int | None:
    """The connected phone's battery percentage, or None when no phone is connected or
    it reports none. Only a device BlueZ shows as a phone counts, so a keyboard's or
    headset's battery never stands in for it."""
    try:
        reply = bus.call_sync(
            BLUEZ, "/", "org.freedesktop.DBus.ObjectManager", "GetManagedObjects",
            None, GLib.VariantType.new("(a{oa{sa{sv}}})"), Gio.DBusCallFlags.NONE, 5000, None,
        )
    except GLib.Error as error:
        log.warning("Could not ask BlueZ for the battery: %s", error.message)
        return None

    for interfaces in reply.unpack()[0].values():
        device = interfaces.get(DEVICE)
        battery = interfaces.get(BATTERY)
        if device and battery and device.get("Connected") and device.get("Icon") == "phone":
            percentage = battery.get("Percentage")
            if isinstance(percentage, int):
                return max(0, min(100, percentage))
    return None


class BatteryRelay:
    """Sends the phone's battery level to the backend: on every BlueZ change, and on a
    heartbeat. Logs only when the level changes."""

    def __init__(self, bus: Gio.DBusConnection) -> None:
        self.bus = bus
        self.last: int | None = None
        self.logged = False
        self.pending = False

    def send(self) -> bool:
        self.pending = False
        percentage = phone_battery(self.bus)
        if percentage != self.last or not self.logged:
            log.info("Phone battery %s", "unknown" if percentage is None else f"{percentage}%")
            self.logged = True
        self.last = percentage
        post("/api/phone/battery", {"percentage": percentage})
        return True  # keeps the heartbeat timer running

    def soon(self, *_args) -> None:
        """A BlueZ change: sends once, shortly, however many signals arrive together."""
        if not self.pending:
            self.pending = True
            GLib.timeout_add(500, lambda: self.send() and False)


def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(levelname)s %(message)s")
    bus = Gio.bus_get_sync(Gio.BusType.SYSTEM, None)
    bus.signal_subscribe(
        OBSERVER,  # sender
        OBSERVER,  # interface
        None,  # any member: ShowNotification and DismissNotification
        "/",  # object path
        None,
        Gio.DBusSignalFlags.NONE,
        on_signal,
    )

    battery = BatteryRelay(bus)
    # A level change, or the phone connecting or disconnecting.
    bus.signal_subscribe(
        BLUEZ, "org.freedesktop.DBus.Properties", "PropertiesChanged", None, None,
        Gio.DBusSignalFlags.NONE,
        lambda _c, _s, _p, _i, _m, parameters: battery.soon() if parameters.unpack()[0] in (BATTERY, DEVICE) else None,
    )
    # BlueZ adds and removes the battery as the phone connects and goes away.
    for member in ("InterfacesAdded", "InterfacesRemoved"):
        bus.signal_subscribe(
            BLUEZ, "org.freedesktop.DBus.ObjectManager", member, "/", None,
            Gio.DBusSignalFlags.NONE, battery.soon,
        )
    battery.send()
    GLib.timeout_add_seconds(BATTERY_HEARTBEAT_SECONDS, battery.send)

    log.info("Relaying %s and the phone battery to %s", OBSERVER, BACKEND)
    GLib.MainLoop().run()


if __name__ == "__main__":
    main()
