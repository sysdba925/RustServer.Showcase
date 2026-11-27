import { useEffect, useRef } from 'react'
import type { ReactNode } from 'react'
import styles from './prototype.module.css'

export function Modal({ titleId, onClose, children, className }: {
  titleId: string
  onClose: () => void
  children: ReactNode
  className?: string
}) {
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const dialog = ref.current
    dialog?.showModal()
    return () => dialog?.close()
  }, [])
  return <dialog ref={ref} className={className ? `${styles.dialog} ${className}` : styles.dialog}
    aria-labelledby={titleId}
    onCancel={event => { event.preventDefault(); onClose() }}>{children}</dialog>
}
