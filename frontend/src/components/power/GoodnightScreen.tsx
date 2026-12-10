import { Moon } from "lucide-react";
import { useSettings } from "../../context/SettingsContext";
import { Bobo } from "../bobo/Bobo";

/**
 * Shown once Goodnight is accepted: the PC is shutting down and the Pi powers off in a
 * few seconds. Covers everything, so nothing invites a last tap. Bobo nods off.
 */
export function GoodnightScreen() {
  const { settings } = useSettings();

  return (
    <div className="absolute inset-0 z-50 flex flex-col items-center justify-center gap-4 bg-black" role="status">
      {settings.bobo !== false ? (
        <Bobo mood="sleepy" size={150} />
      ) : (
        <Moon className="h-14 w-14 text-indigo-200" strokeWidth={1.5} aria-hidden />
      )}
      <p className="text-3xl font-light text-white">Goodnight</p>
      <p className="text-sm text-gray-500">The PC and this hub are turning off.</p>
    </div>
  );
}
