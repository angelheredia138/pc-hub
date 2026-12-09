import { PhoneMissed, X } from "lucide-react";
import { usePhone } from "../../hooks/usePhone";
import { useClock } from "../../hooks/useClock";
import { formatAgo, groupMissedTexts, groupTextSender } from "../../utils/missedTexts";
import { SenderAvatar } from "./SenderAvatar";

/** Props for the MissedTextsSheet component. */
interface MissedTextsSheetProps {
  onClose: () => void;
}

/**
 * The texts and missed calls still unread on the phone, by conversation (a group chat or
 * a person), newest first. A group's texts say who sent each. Reading them on the phone
 * takes them off; Clear empties the Pi's list only.
 */
export function MissedTextsSheet({ onClose }: MissedTextsSheetProps) {
  const { missed, clearMissed } = usePhone();
  const now = useClock();
  const conversations = groupMissedTexts(missed);

  const clear = () => {
    onClose();
    void clearMissed();
  };

  return (
    <div
      className="absolute inset-0 z-40 flex items-center justify-center bg-black/70 p-6"
      onClick={onClose}
      role="dialog"
      aria-modal="true"
      aria-label="Missed texts and calls"
    >
      <div
        className="flex max-h-full w-full max-w-xl flex-col rounded-2xl bg-gray-900 ring-1 ring-white/10"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between gap-3 px-5 pb-3 pt-4">
          <div>
            <h2 className="text-lg font-semibold text-white">Missed</h2>
            <p className="text-sm text-gray-400">Still unread on your phone</p>
          </div>
          <div className="flex items-center gap-1">
            {missed.length > 0 && (
              <button
                onClick={clear}
                className="rounded-full px-4 py-2.5 text-sm font-semibold text-gray-300 ring-1 ring-white/15 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
              >
                Clear
              </button>
            )}
            <button
              onClick={onClose}
              className="rounded-full p-3 text-gray-400 hover:text-white focus:outline-none focus:ring-2 focus:ring-accent"
              aria-label="Close"
            >
              <X className="h-6 w-6" />
            </button>
          </div>
        </div>

        <div className="min-h-0 overflow-y-auto px-5 pb-5">
          {conversations.length === 0 ? (
            <p className="py-6 text-center text-gray-400">You're all caught up.</p>
          ) : (
            <ul className="flex flex-col gap-4">
              {conversations.map((conversation) => (
                <li key={conversation.key} className="flex gap-3">
                  <SenderAvatar
                    name={conversation.title}
                    photoUrl={conversation.photoUrl}
                    badge={conversation.texts.at(-1)?.kind ?? "text"}
                  />
                  <div className="min-w-0 flex-1">
                    <div className="flex items-baseline gap-2">
                      <p className="min-w-0 flex-1 truncate font-semibold text-white">{conversation.title}</p>
                      <span className="shrink-0 text-xs text-gray-500">{formatAgo(conversation.latestAt, now)}</span>
                    </div>
                    <div className="mt-1 flex flex-col gap-1">
                      {conversation.texts.map((t, i) =>
                        t.kind === "missedCall" ? (
                          <p
                            key={`${t.id}:${t.receivedAt}:${i}`}
                            className="flex items-center gap-1.5 text-sm font-medium text-red-400"
                          >
                            <PhoneMissed className="h-4 w-4 shrink-0" aria-hidden />
                            <span className="truncate">{t.body}</span>
                          </p>
                        ) : (
                          <p
                            key={`${t.id}:${t.receivedAt}:${i}`}
                            className="line-clamp-3 whitespace-pre-line wrap-break-word text-sm text-gray-200"
                          >
                            {conversation.isGroup && groupTextSender(t) && (
                              <span className="font-semibold text-gray-400">{groupTextSender(t)}: </span>
                            )}
                            {t.body}
                          </p>
                        ),
                      )}
                    </div>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </div>
  );
}
