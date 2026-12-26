import type { PlaybackUser } from '@/api/client'
import { type RowSize, textWidth } from '@/features/mediaChecks/checkRowsModel'

export const userRowKey = (user: PlaybackUser) => String(user.id)

/** A badge next to a name, in digits. */
const BADGE = 8

/** Every row has the same height. The name's column holds the server's name under it, and the badges beside. */
export const userRowSize = (user: PlaybackUser): RowSize => ({
  height: 53,
  widths: [
    Math.max(textWidth(user.name), user.name === user.serverName ? 0 : textWidth(user.serverName) * 0.86) + (user.isOwner ? BADGE : 0) + (user.keepHistory ? 0 : BADGE + 3),
    textWidth(String(user.plays)),
    user.lastSeenAt ? 1 : 0,
    // One row of each access: its label.
    user.onServer === null ? 1 : 0,
    user.onServer === false ? 1 : 0,
  ],
})
