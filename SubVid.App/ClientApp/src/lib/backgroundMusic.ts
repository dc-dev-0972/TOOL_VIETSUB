export function getBackgroundMusicPreviewTime(
  videoTime: number,
  musicDuration: number,
  videoStart: number,
  trimStart: number,
  loop: boolean,
): number | null {
  const safeDuration = Math.max(0, musicDuration)
  const safeStart = Math.max(0, videoStart)
  const safeTrim = Math.min(Math.max(0, trimStart), Math.max(0, safeDuration - 0.001))
  const playableDuration = safeDuration - safeTrim
  const elapsed = videoTime - safeStart
  if (elapsed < 0 || playableDuration <= 0 || (!loop && elapsed >= playableDuration)) return null
  return safeTrim + (loop ? elapsed % playableDuration : elapsed)
}
