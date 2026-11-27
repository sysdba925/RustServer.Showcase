import styles from './CSharpScriptFile.module.css'

interface CSharpScriptFileProps {
  scriptName: string
  compact?: boolean
}

/**
 * Presentation only: both Catalog ScriptName and Runtime logical names omit
 * the extension. The suffix never enters an API request.
 */
export function CSharpScriptFile({ scriptName, compact = false }: CSharpScriptFileProps) {
  return (
    <span
      aria-label={`Script file: ${scriptName}.cs`}
      className={[styles.script, compact ? styles.compact : ''].filter(Boolean).join(' ')}
      title={`${scriptName}.cs`}
    >
      <svg aria-hidden="true" className={styles.fileIcon} viewBox="0 0 36 42" focusable="false">
        <path d="M5 1.5h17l8.5 8.5v29.5H5a3 3 0 0 1-3-3v-32a3 3 0 0 1 3-3Z" fill="#624a90" stroke="#b39bdb" strokeWidth="1.5" />
        <path d="M22 1.5v8.5h8.5" fill="#b8a2dc" stroke="#b39bdb" strokeWidth="1.5" />
        <rect x="6" y="17" width="23" height="16" rx="3" fill="#2d2440" />
        <text x="17.5" y="28.3" textAnchor="middle" fill="#f7f1ff" fontSize="12.5" fontWeight="800">C#</text>
      </svg>
      <span className={styles.filename}>
        <span className={styles.basename}>{scriptName}</span><span className={styles.extension}>.cs</span>
      </span>
    </span>
  )
}
