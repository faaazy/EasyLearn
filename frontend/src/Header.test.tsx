import '@testing-library/jest-dom/vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import './i18n'
import { Header } from './Header'

test('language switch updates navigation, document language and local preference', async () => {
  const { rerender } = render(<Header today />)
  expect(screen.getByText('Сегодня')).toHaveAttribute('aria-current', 'page')
  const practice = screen.getByRole('link', { name: 'Тренировка' })
  expect(practice).toHaveAttribute('href', '#/practice')
  expect(practice).not.toHaveAttribute('aria-current')
  await userEvent.click(screen.getByRole('button', { name: 'EN' }))
  expect(screen.getByText('Today')).toHaveAttribute('aria-current', 'page')
  expect(document.documentElement.lang).toBe('en')
  expect(localStorage.getItem('language')).toBe('en')
  rerender(<Header today={false} practice />)
  expect(screen.getByRole('link', { name: 'Practice' })).toHaveAttribute('aria-current', 'page')
  expect(screen.getAllByRole('link', { current: 'page' })).toHaveLength(1)
})
