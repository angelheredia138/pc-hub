import { createContext, useCallback, useContext, useState, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { X } from "lucide-react";

/**
 * Every popup on the hub (Bobo's answers, clips, phone texts, Discord messages) sits in one stack at the
 * top centre of the screen and looks the same ({@link ToastCard}). Each kind keeps its own
 * logic and draws into its own slot of the stack, in this order from the top.
 */
const SLOTS = ["bobo", "clips", "phone", "discord"] as const;

/** Which part of the stack a kind of toast draws into. */
export type ToastSlotName = (typeof SLOTS)[number];

type SlotElements = Partial<Record<ToastSlotName, HTMLElement>>;

const SlotContext = createContext<SlotElements>({});

/** Puts the stack on screen, over everything rendered inside it. */
export function ToastStackProvider({ children }: { children: ReactNode }) {
  const [slots, setSlots] = useState<SlotElements>({});
  const register = useCallback((name: ToastSlotName, el: HTMLElement | null) => {
    setSlots((current) => (el && current[name] !== el ? { ...current, [name]: el } : current));
  }, []);

  return (
    <SlotContext.Provider value={slots}>
      {children}
      {/* Clipped rather than spilling off a short screen; older toasts are compact anyway. */}
      <div
        className="pointer-events-none fixed left-1/2 top-4 z-40 flex max-h-[calc(100dvh-2rem)] w-104 max-w-[calc(100vw-2rem)] -translate-x-1/2 flex-col overflow-hidden"
        aria-live="polite"
      >
        {SLOTS.map((name) => (
          <div key={name} ref={(el) => register(name, el)} className="pointer-events-auto flex flex-col" />
        ))}
      </div>
    </SlotContext.Provider>
  );
}

/** Draws its toasts into the shared stack. */
export function ToastSlot({ name, children }: { name: ToastSlotName; children: ReactNode }) {
  const el = useContext(SlotContext)[name];
  return el ? createPortal(children, el) : null;
}

/** The countdown bar along a toast's bottom edge. */
export interface ToastBar {
  durationMs: number;
  /** A colour, such as Discord's blurple; or leave it out and give a class. */
  color?: string;
  className?: string;
  isPaused?: boolean;
  /** Changing it starts the bar over. */
  resetKey?: string;
}

/** Props for the ToastCard component. */
interface ToastCardProps {
  /** The picture on the left: an avatar, a clip's thumbnail. */
  leading: ReactNode;
  title: ReactNode;
  /** Replaces the title's white, e.g. red for a failure. */
  titleClassName?: string;
  /** What goes under the title. */
  children?: ReactNode;
  /** The ✕ button's label, such as "Dismiss text". */
  dismissLabel: string;
  isLeaving: boolean;
  /** Starts it leaving: a tap on the card or the ✕. */
  onLeave: () => void;
  /** Null for no bar (while the toast waits on something). */
  bar: ToastBar | null;
  /** Replaces the grey border, e.g. red for a failure. */
  borderClassName?: string;
}

/**
 * One popup, the same for every kind: picture, bold title, ✕, what it says, and a thin
 * bar counting down to it going away. Tapping it sends it away sooner. It slides in from
 * above and, leaving, fades and folds so the toasts below slide up.
 */
export function ToastCard({
  leading,
  title,
  titleClassName = "text-white",
  children,
  dismissLabel,
  isLeaving,
  onLeave,
  bar,
  borderClassName = "border-gray-700",
}: ToastCardProps) {
  return (
    // The shell folds to zero height as it leaves; the gap below the toast is inside it,
    // so the stack closes up smoothly instead of jumping.
    <div className={`toast-shell ${isLeaving ? "toast-leave" : ""}`}>
      <div className="pb-2">
        <div className={`toast-in overflow-hidden rounded-2xl border bg-black/90 shadow-2xl ${borderClassName}`}>
          <div className="flex cursor-pointer gap-3 p-3" onClick={onLeave}>
            {leading}

            <div className="min-w-0 flex-1">
              <div className="flex items-start gap-2">
                <div className={`min-w-0 flex-1 truncate text-base font-semibold ${titleClassName}`}>{title}</div>
                <button
                  onClick={(e) => {
                    e.stopPropagation();
                    onLeave();
                  }}
                  className="-mr-1 -mt-1 flex h-7 w-7 shrink-0 items-center justify-center rounded-full text-gray-400 transition-colors hover:bg-white/10 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
                  aria-label={dismissLabel}
                >
                  <X className="h-4 w-4" />
                </button>
              </div>

              {children}
            </div>
          </div>

          {bar && (
            <div
              key={bar.resetKey}
              className={`toast-countdown h-0.5 ${bar.className ?? ""}`}
              style={{
                backgroundColor: bar.color,
                animationDuration: `${bar.durationMs}ms`,
                animationPlayState: bar.isPaused || isLeaving ? "paused" : "running",
              }}
              aria-hidden="true"
            />
          )}
        </div>
      </div>
    </div>
  );
}
