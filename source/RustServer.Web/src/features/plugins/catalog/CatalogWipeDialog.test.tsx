import type { ReactNode } from 'react'
import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { CatalogWipeDialog } from './CatalogWipeDialog'

// Only the modal shell is mocked; the Wipe confirmation remains real.
vi.mock('../../catalog-prototype/Modal', () => ({
  Modal: ({ children }: { children: ReactNode }) => <div role="dialog">{children}</div>,
}))

function getConfirmations() {
  const deletion = screen.getByRole('checkbox', { name: 'Confirm that catalog data will be deleted' })
  const recovery = screen.getByRole('checkbox', { name: 'Confirm that recovery requires a backup' })
  const wipe = screen.getByRole('button', { name: 'Wipe catalog data' })
  return { deletion, recovery, wipe }
}

describe('Catalog wipe confirmation (UI-only)', () => {
  it('requires clicks on the checkboxes themselves, not on their adjacent text', () => {
    render(<CatalogWipeDialog onClose={vi.fn()} />)
    const { deletion, recovery } = getConfirmations()

    fireEvent.click(screen.getByText('I understand that catalog data will be deleted.'))
    fireEvent.click(screen.getByText('I understand that recovery requires a backup.'))

    expect(deletion).not.toBeChecked()
    expect(recovery).not.toBeChecked()

    fireEvent.click(deletion)
    expect(deletion).toBeChecked()
    expect(recovery).not.toBeChecked()

    fireEvent.click(recovery)
    expect(recovery).toBeChecked()
  })

  it('changes destructive action appearance after both confirmations but never executes Wipe', () => {
    render(<CatalogWipeDialog onClose={vi.fn()} />)
    const { deletion, recovery, wipe } = getConfirmations()
    const pendingAppearance = wipe.className

    expect(wipe).toBeDisabled()
    fireEvent.click(deletion)
    expect(wipe).toBeDisabled()
    expect(wipe.className).toBe(pendingAppearance)

    fireEvent.click(recovery)
    expect(wipe.className).not.toBe(pendingAppearance)
    expect(wipe).toBeDisabled()
    expect(screen.getByRole('status')).toHaveTextContent('Wipe API is not available yet.')

    fireEvent.click(deletion)
    expect(wipe.className).toBe(pendingAppearance)
  })

  it('resets both confirmations when the dialog is reopened', () => {
    const onClose = vi.fn()
    const { unmount } = render(<CatalogWipeDialog onClose={onClose} />)
    fireEvent.click(getConfirmations().deletion)
    fireEvent.click(getConfirmations().recovery)
    fireEvent.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(onClose).toHaveBeenCalledOnce()
    unmount()

    render(<CatalogWipeDialog onClose={vi.fn()} />)
    expect(getConfirmations().deletion).not.toBeChecked()
    expect(getConfirmations().recovery).not.toBeChecked()
  })
})
