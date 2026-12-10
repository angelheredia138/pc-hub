#!/bin/bash
# ancs-watchdog.sh
# Keeps iPhone notifications flowing after the phone drops and reconnects.
#
# ancs4linux's observer subscribes to the phone's notifications when it sees the phone
# connect. It can miss that event (seen 2026-12-09: the phone reconnected, BlueZ said
# Connected, the observer still thought it was disconnected), and then no texts reach
# the hub until the observer restarts. This reads the real state from BlueZ instead: if a
# phone is connected but its ANCS Notification Source isn't notifying for a while, it
# restarts the observer, which reads the current state and subscribes again.
#
# Runs as root under ancs-watchdog.service (installed by setup-phone.sh). Logs to the
# journal: journalctl -u ancs-watchdog

INTERVAL=${ANCS_WATCHDOG_INTERVAL:-20}   # seconds between checks
GRACE=${ANCS_WATCHDOG_GRACE:-90}         # connected but not subscribed this long: restart
BACKOFF=${ANCS_WATCHDOG_BACKOFF:-300}    # at most one restart per this many seconds

# ANCS's Notification Source characteristic: notifying means the observer is subscribed.
NOTIFICATION_SOURCE=9fbf120d-6301-42d9-8c58-25e699a21dbd

# "ok" if a connected phone's notifications are subscribed, "stale" if a connected phone's
# aren't, "none" if no phone with ANCS is connected.
ancs_state() {
    local result=none char uuid device
    while read -r char; do
        uuid=$(busctl get-property org.bluez "$char" org.bluez.GattCharacteristic1 UUID 2>/dev/null) || continue
        [[ ${uuid,,} == *"$NOTIFICATION_SOURCE"* ]] || continue

        device=${char%%/service*}
        [[ $(busctl get-property org.bluez "$device" org.bluez.Device1 Connected 2>/dev/null) == "b true" ]] || continue

        if [[ $(busctl get-property org.bluez "$char" org.bluez.GattCharacteristic1 Notifying 2>/dev/null) == "b true" ]]; then
            echo ok
            return
        fi
        result=stale
    done < <(busctl tree org.bluez --list 2>/dev/null | grep -E '/dev_[^/]+/service[0-9a-f]+/char[0-9a-f]+$')
    echo "$result"
}

echo "Watching iPhone notifications (check every ${INTERVAL} s, restart after ${GRACE} s unsubscribed)"
stale_since=0
last_restart=0
while true; do
    now=$(date +%s)
    if [[ $(ancs_state) == stale ]]; then
        (( stale_since == 0 )) && stale_since=$now
        if (( now - stale_since >= GRACE && now - last_restart >= BACKOFF )); then
            echo "Phone connected but notifications not subscribed for $((now - stale_since)) s: restarting ancs4linux-observer"
            systemctl restart ancs4linux-observer.service
            last_restart=$now
            stale_since=0
        fi
    else
        stale_since=0
    fi
    sleep "$INTERVAL"
done
