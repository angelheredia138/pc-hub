import { useCallback, useEffect, useState } from "react";
import { Bluetooth, BluetoothSearching, Smartphone } from "lucide-react";
import { useSettings } from "../../context/SettingsContext";
import { usePhone } from "../../hooks/usePhone";
import * as settingsService from "../../services/settingsService";
import type { PhoneLinkStatus } from "../../models/settings";
import { Toggle } from "./Toggle";

/** How often the link is checked: quickly while pairing, to catch the new phone. */
const PAIRING_POLL_MS = 2000;
const IDLE_POLL_MS = 10000;

/**
 * The phone's Bluetooth link: who's connected, and pairing a new phone. Pairing
 * advertises the hub as "PC Hub" for two minutes; it stops early once a phone pairs.
 * Also the switch for the PC's ding and ringtone.
 */
export function PhoneSection() {
  const { settings, update } = useSettings();
  const pcSounds = settings.pcSounds ?? true;
  const { battery } = usePhone();
  const [status, setStatus] = useState<PhoneLinkStatus | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [now, setNow] = useState(() => Date.now());

  const refresh = useCallback(async () => {
    try {
      setStatus(await settingsService.getPhoneStatus());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Couldn't check the phone.");
    }
  }, []);

  const pairing = status?.pairingUntil != null;

  useEffect(() => {
    void refresh();
    const timer = setInterval(() => void refresh(), pairing ? PAIRING_POLL_MS : IDLE_POLL_MS);
    return () => clearInterval(timer);
  }, [refresh, pairing]);

  useEffect(() => {
    if (!pairing) return;
    const tick = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(tick);
  }, [pairing]);

  const run = async (action: () => Promise<PhoneLinkStatus>) => {
    setBusy(true);
    setError(null);
    try {
      setStatus(await action());
      setNow(Date.now());
    } catch (e) {
      setError(e instanceof Error ? e.message : "Bluetooth didn't answer.");
    } finally {
      setBusy(false);
    }
  };

  if (status && !status.isAvailable) {
    return <p className="text-sm text-gray-400">Bluetooth is only available on the Pi.</p>;
  }

  const secondsLeft = status?.pairingUntil
    ? Math.max(0, Math.round((Date.parse(status.pairingUntil) - now) / 1000))
    : 0;

  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-center gap-4 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
        <Smartphone
          className={`h-8 w-8 shrink-0 ${status?.connectedDevice ? "text-accent-light" : "text-gray-500"}`}
          strokeWidth={1.75}
          aria-hidden
        />
        <div className="min-w-0">
          <p className="truncate font-semibold text-white">
            {status === null ? "Checking…" : (status.connectedDevice ?? "No phone connected")}
          </p>
          <p className="text-sm text-gray-400">
            {status?.connectedDevice ? "Connected. Texts show up here." : "Texts appear once your phone reconnects."}
            {status?.connectedDevice && battery !== null && ` · ${battery}% battery`}
            {status && ` · ${status.pairedCount} paired`}
          </p>
        </div>
      </div>

      {pairing ? (
        <div className="flex items-center gap-4 rounded-2xl bg-accent/15 p-4 ring-1 ring-accent/40">
          <BluetoothSearching className="h-8 w-8 shrink-0 animate-pulse text-accent-light" aria-hidden />
          <div className="min-w-0 flex-1">
            <p className="font-semibold text-white">Pairing… {Math.floor(secondsLeft / 60)}:{String(secondsLeft % 60).padStart(2, "0")}</p>
            <p className="text-sm text-gray-300">
              On the iPhone: Settings › Bluetooth › <span className="font-semibold">PC Hub</span>, then allow
              notifications.
            </p>
          </div>
          <button
            onClick={() => void run(settingsService.stopPairing)}
            disabled={busy}
            className="h-12 shrink-0 rounded-full bg-white/10 px-5 font-semibold text-white disabled:opacity-40 focus:outline-none focus:ring-2 focus:ring-accent"
          >
            Stop
          </button>
        </div>
      ) : (
        <button
          onClick={() => void run(settingsService.startPairing)}
          disabled={busy || status === null}
          className="flex h-16 items-center gap-3 rounded-xl bg-white/[0.07] px-4 text-left ring-1 ring-white/10 active:scale-[0.98] disabled:opacity-40 focus:outline-none focus:ring-2 focus:ring-accent"
        >
          <Bluetooth className="h-6 w-6 shrink-0 text-white" aria-hidden />
          <div>
            <p className="font-semibold text-white">Pair a new phone</p>
            <p className="text-xs text-gray-400">The hub shows up as "PC Hub" for 2 minutes</p>
          </div>
        </button>
      )}

      <div className="flex items-center justify-between gap-4 rounded-2xl bg-white/[0.07] p-4 ring-1 ring-white/10">
        <div>
          <p className="font-semibold text-white">Sounds on the PC</p>
          <p className="text-sm text-gray-400">A ding for each text and a ringtone while a call rings.</p>
        </div>
        <Toggle
          checked={pcSounds}
          onChange={(on) => void update({ ...settings, pcSounds: on })}
          label="Sounds on the PC"
        />
      </div>

      {status?.justPaired && !pairing && (
        <p className="text-sm text-accent-light">Paired with {status.justPaired}.</p>
      )}
      {error && <p className="text-sm text-red-400">{error}</p>}
    </div>
  );
}
