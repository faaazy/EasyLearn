import '@testing-library/jest-dom/vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { expect, test } from 'vitest'
import './i18n'
import { Header } from './Header'

test('language switch updates navigation, document language and local preference', async () => {
  render(<Header today />)
  expect(screen.getByText('Сегодня')).toHaveAttribute('aria-current', 'page')
  await userEvent.click(screen.getByRole('button', { name: 'EN' }))
  expect(screen.getByText('Today')).toHaveAttribute('aria-current', 'page')
  expect(document.documentElement.lang).toBe('en')
  expect(localStorage.getItem('language')).toBe('en')
})
