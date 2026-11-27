import type { ManualUpdateOperation, ManualUpdateWorkflowState, OxideVersionResponse, PrepareRustMode } from './manual-update-api'
import { oxideCompatibilityLabel } from './manual-update-presentation'
import type { ManualStage } from './manual-update-presentation'
import styles from './ManualUpdatePanel.module.css'

interface Props {
  stage: ManualStage
  workflow: ManualUpdateWorkflowState | null
  operation: ManualUpdateOperation | null
  canCheck: boolean
  checking: boolean
  onCheck: () => void
  preparationMode: PrepareRustMode
  requestedPreparationMode: PrepareRustMode | null
  onPreparationModeChange: (mode: PrepareRustMode) => void
  canPrepare: boolean
  preparing: boolean
  onPrepare: () => void
  canApply: boolean
  applying: boolean
  onApply: () => void
  oxideVersions: OxideVersionResponse[] | null
  oxideLoading: boolean
  oxideError: string | null
  selectedOxideTag: string | null
  onSelectOxide: (tag: string) => void
  onLoadOxideVersions: () => void
  canLoadOxideVersions: boolean
  canApplyOxide: boolean
  applyingOxide: boolean
  onApplyOxide: () => void
  canPublish: boolean
  publishing: boolean
  publishConfirmationOpen: boolean
  onRequestPublish: () => void
  onConfirmPublish: () => void
  onCancelPublish: () => void
  onOpenReleaseApply: () => void
}

const show = (value: string | null | undefined, fallback = 'Not prepared') =>
  value && value.trim() ? value : fallback

export function ManualUpdateStage({
  stage, workflow, operation, canCheck, checking, onCheck,
  preparationMode, requestedPreparationMode, onPreparationModeChange,
  canPrepare, preparing, onPrepare, canApply, applying, onApply,
  oxideVersions, oxideLoading, oxideError, selectedOxideTag, onSelectOxide,
  onLoadOxideVersions, canLoadOxideVersions, canApplyOxide, applyingOxide, onApplyOxide,
  canPublish, publishing, publishConfirmationOpen, onRequestPublish, onConfirmPublish,
  onCancelPublish, onOpenReleaseApply,
}: Props) {
  const results = workflow?.stageResults

  if (stage === 'Source') {
    return <>
      <div className={styles.stageHeading}>
        <h3>Source</h3>
        <button type="button" className={styles.primary} disabled={!canCheck || checking} onClick={onCheck}>
          {checking ? 'Checking…' : 'Check State'}
        </button>
      </div>
      <dl className={styles.details}>
        <dt>Source Release</dt><dd>{show(workflow?.sourceRelease?.releaseId, 'Not confirmed')}</dd>
        <dt>Rust Build ID</dt><dd>{show(workflow?.sourceRelease?.rustBuildId, 'Not confirmed')}</dd>
        <dt>Current Archive</dt><dd>{show(workflow?.sourceRelease?.cleanRustArchiveReference, 'Not checked')}</dd>
      </dl>
      <p className={styles.note}>Check State confirms the applied published Release and its clean Rust archive. Manual Update cannot select a Release or reconstruct it from Runtime files.</p>
      {!workflow?.completedStages.includes('Source') && <button type="button" className={styles.linkButton}
        onClick={onOpenReleaseApply}>Open Release Apply</button>}
    </>
  }

  if (stage === 'UpdateRust') {
    const savedMode = results?.prepareRust?.mode
    const knownMode = savedMode ?? (preparing ? requestedPreparationMode : preparationMode)
    return <>
      <div className={styles.stageHeading}>
        <h3>Update Rust</h3>
        <button className={styles.primary} disabled={!canPrepare || preparing} type="button" onClick={onPrepare}>
          {preparing ? 'Preparing…' : 'Update Rust'}
        </button>
      </div>
      <div className={styles.preparation}>
        <dl className={styles.details}>
          <dt>Source Rust Build ID</dt><dd>{show(workflow?.sourceRelease?.rustBuildId, 'Not confirmed')}</dd>
          <dt>Selected mode</dt><dd>{knownMode === 'steamCMD' ? 'SteamCMD' :
            knownMode === 'keepCurrent' ? 'Keep current Rust' : 'Awaiting server result'}</dd>
          <dt>Preparation status</dt><dd>{workflow?.completedStages.includes('UpdateRust')
            ? 'Completed' : operation?.status ?? 'Not started'}</dd>
          <dt>Prepared Rust Build ID</dt><dd>{show(results?.prepareRust?.rustBuildId ?? workflow?.rustBuildId)}</dd>
          <dt>Rust Workspace</dt><dd>{show(results?.prepareRust?.preparedWorkspaceReference ?? workflow?.preparedRustWorkspaceReference)}</dd>
          <dt>Rust Draft</dt><dd>{show(results?.prepareRust?.rustDraft.reference ?? workflow?.drafts.rust?.reference)}</dd>
        </dl>
        <fieldset className={styles.options} disabled={!canPrepare || preparing}>
          <legend>Rust preparation path</legend>
          <label>
            <input type="radio" name="manual-rust-path" value="steamCMD"
              checked={knownMode === 'steamCMD'}
              onChange={() => onPreparationModeChange('steamCMD')} />
            Update Rust with SteamCMD
          </label>
          <label>
            <input type="radio" name="manual-rust-path" value="keepCurrent"
              checked={knownMode === 'keepCurrent'}
              onChange={() => onPreparationModeChange('keepCurrent')} />
            Keep current Rust — change Oxide only
          </label>
          <p className={styles.note}>{knownMode === 'keepCurrent'
            ? 'Reuses the clean Rust archive from the applied Release. Apply Rust is still a separate required stage.'
            : 'SteamCMD updates a clean Workspace and creates a verified Rust Draft. Runtime is not modified.'}</p>
          {preparing && !knownMode && <p className={styles.note}>
            The requested mode cannot be recovered from an active operation until the server reports its result.
          </p>}
        </fieldset>
      </div>
    </>
  }

  if (stage === 'ApplyRust') {
    const applied = results?.applyRust
    return <>
      <div className={styles.stageHeading}>
        <h3>Apply Rust</h3>
        <button className={styles.primary} disabled={!canApply || applying} type="button" onClick={onApply}>
          {applying ? 'Applying…' : 'Apply Rust'}
        </button>
      </div>
      <dl className={styles.details}>
        <dt>Prepared Rust Build ID</dt><dd>{show(results?.prepareRust?.rustBuildId ?? workflow?.rustBuildId)}</dd>
        <dt>Source</dt><dd>{show(results?.prepareRust?.preparedWorkspaceReference ?? workflow?.preparedRustWorkspaceReference)}</dd>
        <dt>Target</dt><dd>Runtime</dd>
        <dt>Execution</dt><dd>{workflow?.completedStages.includes('ApplyRust')
          ? 'Completed' : operation?.status ?? 'Not started'}</dd>
        <dt>Verification</dt><dd>{applied
          ? applied.reusedExistingRuntime
            ? 'Existing Runtime Rust verified' : 'Rust applied and verified'
          : 'Not verified'}</dd>
        <dt>Verified Rust Build ID</dt><dd>{show(applied?.rustBuildId, 'Not verified')}</dd>
      </dl>
      <p className={styles.note}>The game server must be stopped. Web checks server status before submission;
        Control validates the stopped Runtime and verifies the applied Rust files.</p>
      <p className={styles.note}>Keep current Rust does not skip Apply Rust. This stage never creates a Draft archive.</p>
    </>
  }

  if (stage === 'Oxide') {
    const verifiedOxide = workflow?.completedStages.includes('Oxide') ? results?.applyOxide : null
    return <>
      <div className={styles.stageHeading}><h3>Oxide</h3>
        <div className={styles.stageActions}>
          <button type="button" disabled={!canLoadOxideVersions || oxideLoading}
            onClick={onLoadOxideVersions}>
            {oxideLoading ? 'Loading Versions…' : oxideVersions === null ? 'Load Versions' : 'Refresh'}
          </button>
          <button className={styles.primary} type="button" disabled={!canApplyOxide || applyingOxide}
            onClick={onApplyOxide}>
            {applyingOxide ? 'Applying Oxide…' : 'Apply Oxide'}
          </button>
        </div>
      </div>
      <p>Rust Build ID: {show(workflow?.rustBuildId)}</p>
      <p className={styles.note}>Compatibility is declared upstream; it does not confirm testing with this Rust build.
        Applying Oxide requires the game server to be stopped.</p>
      <div className={styles.versionPlaceholder} aria-label="Oxide versions">
        {oxideLoading ? <p role="status">Loading Oxide versions…</p> :
          oxideVersions === null ? <p>Oxide versions have not been loaded. Select Load Versions to request the current catalog.</p> :
          oxideVersions.length === 0 ? <p>No Oxide versions were returned.</p> :
          <div className={styles.versionList}>
            <table className={styles.versionTable}>
              <thead><tr>
                <th scope="col">Select</th><th scope="col">Version</th><th scope="col">Release date</th>
                <th scope="col">Rust client compatibility</th><th scope="col">Linux archive</th><th scope="col">Prerelease</th>
              </tr></thead>
              <tbody>{oxideVersions.map(version => {
                const selectable = version.linuxArchiveAvailable && canLoadOxideVersions && !applyingOxide
                return <tr key={version.tagName}
                  className={[
                    selectedOxideTag === version.tagName ? styles.selectedVersionRow : '',
                    selectable ? styles.selectableVersionRow : '',
                  ].filter(Boolean).join(' ')}
                  aria-selected={selectedOxideTag === version.tagName}
                  onClick={() => { if (selectable) onSelectOxide(version.tagName) }}>
                  <td><input type="radio" name="manual-oxide-version"
                    aria-label={'Select Oxide ' + version.tagName}
                    checked={selectedOxideTag === version.tagName}
                    disabled={!selectable}
                    onChange={() => onSelectOxide(version.tagName)} /></td>
                <td>{version.tagName}</td>
                <td>{version.publishedAt?.slice(0, 10) ?? 'Unknown'}</td>
                <td>{oxideCompatibilityLabel(version)}</td>
                <td>{version.linuxArchiveAvailable ? 'Available' : 'Unavailable'}</td>
                  <td>{version.prerelease ? 'Yes' : 'No'}</td>
                </tr>
              })}</tbody>
            </table>
          </div>}
      </div>
      {oxideError && <div className={styles.errorBox} role="alert">
        <strong>Cannot load Oxide versions</strong>
        <p>{oxideError}</p>
      </div>}
      <dl className={styles.details}>
        <dt>Selected Oxide</dt><dd>{show(verifiedOxide?.oxideVersionId ?? workflow?.oxideVersionId ??
          selectedOxideTag, 'Not selected')}</dd>
        <dt>Oxide Draft Archive</dt><dd>{show(verifiedOxide?.oxideDraft.reference ?? workflow?.drafts.oxide?.reference)}</dd>
        <dt>Verification</dt><dd>{verifiedOxide ? 'Applied and Draft retained by Control' : 'Not verified'}</dd>
      </dl>
    </>
  }

  const published = workflow?.completedStages.includes('CreateRelease') && results?.publishRelease?.releaseId
  return <>
    <div className={styles.stageHeading}><h3>Create Release</h3>
      <button className={styles.primary} type="button" disabled={!canPublish || publishing || publishConfirmationOpen}
        onClick={onRequestPublish}>
        {publishing ? 'Publishing…' : 'Create Release'}
      </button>
    </div>
    <dl className={styles.details}>
      <dt>Rust Build ID</dt><dd>{show(workflow?.rustBuildId)}</dd>
      <dt>Oxide version</dt><dd>{show(workflow?.oxideVersionId, 'Not applied')}</dd>
      <dt>Rust Draft</dt><dd>{show(workflow?.drafts.rust?.reference)}</dd>
      <dt>Oxide Draft</dt><dd>{show(workflow?.drafts.oxide?.reference)}</dd>
      <dt>Release assets</dt><dd>rust.zip · oxide.zip · manifest.json</dd>
      <dt>Published Release</dt><dd>{published || 'Not published'}</dd>
    </dl>
    <p className={styles.note}>Release publication validates the prepared pair, creates a manifest and
      uploads three separate assets. The game server is not automatically started, stopped or tested.</p>
    {!published && <p className={styles.note}>
      {canPublish ? 'Prepared pair is ready for an explicit publication request.' :
        'Publication is unavailable until Control confirms both applied versions and verified Drafts.'}
    </p>}
    {publishConfirmationOpen && <div className={styles.confirmation} role="group"
      aria-label="Confirm Create Release">
      <strong>Confirm Create Release</strong>
      <p>Publish this Rust/Oxide pair to GitHub using the retained Rust and Oxide Drafts?
        This does not confirm gameplay testing or start the server.</p>
      <div className={styles.stageActions}>
        <button className={styles.primary} type="button" disabled={!canPublish || publishing}
          onClick={onConfirmPublish}>Confirm Publish</button>
        <button type="button" onClick={onCancelPublish} disabled={publishing}>Cancel</button>
      </div>
    </div>}
  </>
}
