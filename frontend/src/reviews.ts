import { useEffect, useState } from 'react'

export type ReviewInfo = { dueAt: string | null; reviewVersion: number }
export type ReviewCard = ReviewInfo & { id: string; courseId: string; version: number }

export function reviewTiming(dueAt: string | null, now: Date) {
  if (!dueAt) return 'newCardDue'
  const due = new Date(dueAt)
  if (due <= now) return 'readyNow'
  const midnight = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1)
  return due < midnight ? 'laterToday' : 'futureReview'
}

export function reviewTime(value: string, language: string) {
  return new Date(value).toLocaleString(language, {
    day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit',
  })
}

// The browser supplies the learner's current timezone, including DST changes.
export function useReviewClock(cards: ReviewInfo[]) {
  const [now, setNow] = useState(() => new Date())
  useEffect(() => {
    const update = () => setNow(new Date())
    let next = new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1).getTime()
    for (const card of cards) {
      const due = card.dueAt && Date.parse(card.dueAt)
      if (due && due > now.getTime()) next = Math.min(next, due)
    }
    const timer = setTimeout(update, Math.max(1, next - Date.now()))
    window.addEventListener('focus', update)
    document.addEventListener('visibilitychange', update)
    return () => {
      clearTimeout(timer)
      window.removeEventListener('focus', update)
      document.removeEventListener('visibilitychange', update)
    }
  }, [cards, now])
  return now
}
