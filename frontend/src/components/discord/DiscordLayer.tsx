import type { ReactNode } from "react";
import { useDiscord } from "../../hooks/useDiscord";
import { ErrorMessage } from "../ErrorMessage";
import { CallBox } from "./CallBox";
import { CallSheet } from "./CallSheet";
import type { DiscordNotification } from "../../models/discord";
import { IncomingCallOverlay } from "./IncomingCallOverlay";
import { NotificationToasts } from "./NotificationToasts";
import { OngoingCallChip } from "./OngoingCallChip";

/** Props for the DiscordLayer component. */
export interface DiscordLayerProps {
  /**
   * The page's own top-left content (the playback error), stacked under the call box
   * so the two never overlap. Shown even when Discord control is disabled.
   */
  children?: ReactNode;
}

/** How many calls-in-progress chips to show at once; the most recent come first. */
const MAX_ONGOING_CHIPS = 2;

const NO_NOTIFICATIONS: DiscordNotification[] = [];

/**
 * Everything Discord on a page: the slim call box (a tap opens the call sheet) and
 * calls-in-progress chips in the top-left corner, message toasts beside them, the call
 * sheet, the incoming-call overlay, and command errors. (Why Discord isn't live is a
 * dot under the home screen's weather, DiscordHealthDot.) While idle and healthy it shows nothing,
 * so the playback design is untouched until there is something to show.
 */
export function DiscordLayer({ children }: DiscordLayerProps) {
  const discord = useDiscord();

  const state = discord.isDisabled ? null : discord.state;
  const call = state?.call ?? null;

  const incoming = state?.incomingCall ?? null;
  const ongoing = state?.ongoingCalls?.slice(0, MAX_ONGOING_CHIPS) ?? [];
  const hasCorner = call !== null || ongoing.length > 0 || Boolean(children);
  // A stable empty list: a fresh [] on every render would look like a new push.
  const notifications = state ? (state.notifications ?? NO_NOTIFICATIONS) : null;

  return (
    <>
      {/* The corner column. Message toasts render here but show in the shared stack, top centre. */}
      <div className="pointer-events-none absolute left-4 top-4 z-30 flex items-start gap-3">
        {hasCorner && (
          // data-discord-corner: pages with content in this corner measure it to keep clear.
          <div data-discord-corner className="pointer-events-auto flex max-w-sm flex-col items-start gap-2">
            {state && call && (
              <div className={discord.isStale ? "opacity-60" : undefined}>
                <CallBox state={state} isLive={discord.isLive} onOpen={discord.openCallSheet} />
              </div>
            )}

            {ongoing.map((c) => (
              <div key={c.channelId} className={discord.isStale ? "opacity-60" : undefined}>
                <OngoingCallChip call={c} isLive={discord.isLive} onJoin={discord.answer} />
              </div>
            ))}

            {children}
          </div>
        )}

        <NotificationToasts notifications={notifications} isLive={!discord.isStale} />
      </div>

      {state && discord.error && (
        <div className="absolute bottom-28 left-1/2 z-50 w-[min(28rem,90vw)] -translate-x-1/2">
          <ErrorMessage message={discord.error} onDismiss={discord.clearError} />
        </div>
      )}

      {state && discord.isCallSheetOpen && (
        <CallSheet
          state={state}
          isLive={discord.isLive}
          onClose={discord.closeCallSheet}
          onLeave={discord.leave}
          onMute={discord.setSelfMute}
          onDeafen={discord.setSelfDeafen}
          onUserVolume={discord.setUserVolume}
          onUserMute={discord.setUserMute}
        />
      )}

      {incoming && (
        <IncomingCallOverlay
          key={incoming.channelId}
          call={incoming}
          isLive={discord.isLive}
          onAnswer={discord.answer}
          onIgnore={discord.dismissIncoming}
        />
      )}
    </>
  );
}
