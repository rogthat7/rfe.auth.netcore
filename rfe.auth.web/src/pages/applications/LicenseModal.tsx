/* ─── Product Key & Activation Management Modal ─────────────────────────────── */
import { useEffect, useState } from 'react'
import {
  AlertTriangle,
  Check,
  ChevronDown,
  ChevronUp,
  Copy,
  KeyRound,
  Plus,
  RefreshCw,
  Server,
  ShieldAlert,
  Trash2,
} from 'lucide-react'
import { toast } from 'sonner'
import { Modal } from '../../components/ui/Modal/Modal'
import { Button } from '../../components/ui/Button/Button'
import { Badge } from '../../components/ui/Badge/Badge'
import { licenseService } from '../../services/license.service'
import type { Application } from '../../types/application.types'
import type {
  IssueLicenseResponse,
  LicenseDetail,
  LicenseStatus,
  LicenseSummary,
  UpdateLicenseRequest,
} from '../../types/license.types'
import styles from './LicenseModal.module.css'

interface LicenseModalProps {
  open: boolean
  app: Application | null
  onClose: () => void
}

function getStatusVariant(status: LicenseStatus): 'green' | 'orange' | 'red' {
  if (status === 'Active') return 'green'
  if (status === 'Suspended') return 'orange'
  return 'red'
}

function formatDate(value?: string | null): string {
  if (!value) return 'Never'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return date.toLocaleString()
}

function toDatetimeLocalValue(iso?: string | null): string {
  if (!iso) return ''
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) return ''
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`
}

function parseOriginsInput(raw: string): string[] {
  return raw
    .split(/[\n,]+/)
    .map((entry) => entry.trim())
    .filter(Boolean)
}

function parseMetadataInput(raw: string): { valid: true; value?: Record<string, unknown> } | { valid: false; error: string } {
  const trimmed = raw.trim()
  if (!trimmed) {
    return { valid: true, value: undefined }
  }
  try {
    const parsed: unknown = JSON.parse(trimmed)
    if (typeof parsed !== 'object' || parsed === null || Array.isArray(parsed)) {
      return { valid: false, error: 'Metadata must be a JSON object (e.g. {"tier":"pro"}).' }
    }
    return { valid: true, value: parsed as Record<string, unknown> }
  } catch {
    return { valid: false, error: 'Metadata contains invalid JSON.' }
  }
}

function getApiErrorMessage(err: unknown, fallback: string): string {
  return (
    (err as { response?: { data?: { message?: string } } })?.response?.data?.message ??
    fallback
  )
}

export function LicenseModal({ open, app, onClose }: LicenseModalProps) {
  const [licenses, setLicenses] = useState<LicenseSummary[]>([])
  const [loadingList, setLoadingList] = useState(false)

  // Issue form state
  const [showIssueForm, setShowIssueForm] = useState(false)
  const [issuing, setIssuing] = useState(false)
  const [issueLabel, setIssueLabel] = useState('')
  const [issueMaxInstances, setIssueMaxInstances] = useState('1')
  const [issueExpiresAt, setIssueExpiresAt] = useState('')
  const [issueLeaseTtl, setIssueLeaseTtl] = useState('86400')
  const [issueOrigins, setIssueOrigins] = useState('')
  const [issueMetadata, setIssueMetadata] = useState('')

  // One-time plaintext secret banner
  const [issuedKey, setIssuedKey] = useState<IssueLicenseResponse | null>(null)
  const [copiedKey, setCopiedKey] = useState(false)
  const [copyMorphing, setCopyMorphing] = useState(false)

  // Expanded license detail + edit/revoke state
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [detail, setDetail] = useState<LicenseDetail | null>(null)
  const [loadingDetail, setLoadingDetail] = useState(false)

  const [editLabel, setEditLabel] = useState('')
  const [editMaxInstances, setEditMaxInstances] = useState('1')
  const [editExpiresAt, setEditExpiresAt] = useState('')
  const [clearExpiresAt, setClearExpiresAt] = useState(false)
  const [editLeaseTtl, setEditLeaseTtl] = useState('')
  const [clearLeaseTtl, setClearLeaseTtl] = useState(false)
  const [editOrigins, setEditOrigins] = useState('')
  const [editMetadata, setEditMetadata] = useState('')
  const [editStatus, setEditStatus] = useState<'Active' | 'Suspended'>('Active')
  const [savingEdit, setSavingEdit] = useState(false)

  const [revokeReason, setRevokeReason] = useState('')
  const [confirmRevoke, setConfirmRevoke] = useState(false)
  const [revoking, setRevoking] = useState(false)
  const [deactivatingId, setDeactivatingId] = useState<string | null>(null)

  function syncEditForm(license: LicenseDetail) {
    setEditLabel(license.label ?? '')
    setEditMaxInstances(String(license.maxInstances))
    setEditExpiresAt(toDatetimeLocalValue(license.expiresAt))
    setClearExpiresAt(false)
    setEditLeaseTtl(license.leaseTtlSeconds ? String(license.leaseTtlSeconds) : '')
    setClearLeaseTtl(false)
    setEditOrigins((license.allowedOrigins ?? []).join('\n'))
    setEditMetadata(
      license.metadata && Object.keys(license.metadata).length > 0
        ? JSON.stringify(license.metadata, null, 2)
        : ''
    )
    setEditStatus(license.status === 'Suspended' ? 'Suspended' : 'Active')
    setRevokeReason('')
    setConfirmRevoke(false)
  }

  async function loadLicenses(targetAppId: string) {
    setLoadingList(true)
    try {
      const items = await licenseService.listLicenses(targetAppId)
      setLicenses(items)
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to load product keys'))
    } finally {
      setLoadingList(false)
    }
  }

  async function loadDetail(licenseId: string) {
    setLoadingDetail(true)
    try {
      const data = await licenseService.getLicenseById(licenseId)
      setDetail(data)
      syncEditForm(data)
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to load license details'))
    } finally {
      setLoadingDetail(false)
    }
  }

  const currentAppId = app?.appId

  // Reset transient state (including one-time plaintext key) on close or app change
  useEffect(() => {
    setIssuedKey(null)
    setCopiedKey(false)
    setShowIssueForm(false)
    setSelectedId(null)
    setDetail(null)
    setConfirmRevoke(false)
    setRevokeReason('')

    if (open && currentAppId) {
      void loadLicenses(currentAppId)
    } else {
      setLicenses([])
    }
  }, [open, currentAppId])

  function handleSelectLicense(licenseId: string) {
    if (selectedId === licenseId) {
      setSelectedId(null)
      setDetail(null)
      return
    }
    setSelectedId(licenseId)
    void loadDetail(licenseId)
  }

  async function handleIssue(e: React.FormEvent) {
    e.preventDefault()
    if (!app) return

    const maxInstancesNum = Number.parseInt(issueMaxInstances, 10)
    if (Number.isNaN(maxInstancesNum) || maxInstancesNum < 1) {
      toast.error('Max instances must be at least 1.')
      return
    }

    const leaseTtlNum = issueLeaseTtl.trim() ? Number.parseInt(issueLeaseTtl, 10) : undefined
    if (leaseTtlNum !== undefined && (Number.isNaN(leaseTtlNum) || leaseTtlNum <= 0)) {
      toast.error('Lease TTL must be a positive number of seconds.')
      return
    }

    const parsedMeta = parseMetadataInput(issueMetadata)
    if (!parsedMeta.valid) {
      toast.error(parsedMeta.error)
      return
    }

    let expiresAtIso: string | undefined
    if (issueExpiresAt.trim()) {
      const parsedDate = new Date(issueExpiresAt)
      if (Number.isNaN(parsedDate.getTime())) {
        toast.error('Expiration date is invalid.')
        return
      }
      expiresAtIso = parsedDate.toISOString()
    }

    setIssuing(true)
    try {
      const created = await licenseService.issueLicense({
        appId: app.appId,
        label: issueLabel.trim() || undefined,
        maxInstances: maxInstancesNum,
        leaseTtlSeconds: leaseTtlNum,
        expiresAt: expiresAtIso,
        allowedOrigins: parseOriginsInput(issueOrigins),
        metadata: parsedMeta.value,
      })

      setIssuedKey(created)
      setCopiedKey(false)
      setShowIssueForm(false)
      setIssueLabel('')
      setIssueMaxInstances('1')
      setIssueExpiresAt('')
      setIssueLeaseTtl('86400')
      setIssueOrigins('')
      setIssueMetadata('')
      toast.success('Product key issued. Copy it now — it will not be shown again.')
      await loadLicenses(app.appId)
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to issue product key'))
    } finally {
      setIssuing(false)
    }
  }

  async function handleCopyKey() {
    if (!issuedKey) return
    try {
      await navigator.clipboard.writeText(issuedKey.productKey)
      setCopyMorphing(true)
      window.setTimeout(() => {
        setCopiedKey(true)
        setCopyMorphing(false)
      }, 90)
      toast.success('Product key copied to clipboard')
    } catch {
      toast.error('Clipboard access failed — please copy the key manually')
    }
  }

  async function handleSaveEdit(e: React.FormEvent) {
    e.preventDefault()
    if (!app || !detail) return

    const maxInstancesNum = Number.parseInt(editMaxInstances, 10)
    if (Number.isNaN(maxInstancesNum) || maxInstancesNum < 1) {
      toast.error('Max instances must be at least 1.')
      return
    }

    const parsedMeta = parseMetadataInput(editMetadata)
    if (!parsedMeta.valid) {
      toast.error(parsedMeta.error)
      return
    }

    const payload: UpdateLicenseRequest = {
      label: editLabel.trim(),
      maxInstances: maxInstancesNum,
      allowedOrigins: parseOriginsInput(editOrigins),
      metadata: parsedMeta.value ?? {},
    }

    if (detail.status !== 'Revoked') {
      payload.status = editStatus
    }

    if (clearExpiresAt) {
      payload.clearExpiresAt = true
    } else if (editExpiresAt.trim()) {
      const parsedDate = new Date(editExpiresAt)
      if (Number.isNaN(parsedDate.getTime())) {
        toast.error('Expiration date is invalid.')
        return
      }
      payload.expiresAt = parsedDate.toISOString()
    }

    if (clearLeaseTtl) {
      payload.clearLeaseTtl = true
    } else if (editLeaseTtl.trim()) {
      const ttlNum = Number.parseInt(editLeaseTtl, 10)
      if (Number.isNaN(ttlNum) || ttlNum <= 0) {
        toast.error('Lease TTL must be greater than 0.')
        return
      }
      payload.leaseTtlSeconds = ttlNum
    }

    setSavingEdit(true)
    try {
      await licenseService.updateLicense(detail.licenseId, payload)
      toast.success('License settings updated')
      await Promise.all([loadLicenses(app.appId), loadDetail(detail.licenseId)])
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to update license'))
    } finally {
      setSavingEdit(false)
    }
  }

  async function handleDeactivateSeat(activationId: string, instanceId: string) {
    if (!app || !detail) return
    setDeactivatingId(activationId)
    try {
      await licenseService.deactivateInstance(detail.licenseId, activationId)
      toast.success(`Seat "${instanceId}" deactivated`)
      await Promise.all([loadLicenses(app.appId), loadDetail(detail.licenseId)])
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to deactivate instance seat'))
    } finally {
      setDeactivatingId(null)
    }
  }

  async function handleRevoke() {
    if (!app || !detail) return
    setRevoking(true)
    try {
      await licenseService.revokeLicense(detail.licenseId, {
        reason: revokeReason.trim() || undefined,
        status: 'Revoked',
      })
      toast.success('Product key revoked')
      setConfirmRevoke(false)
      await Promise.all([loadLicenses(app.appId), loadDetail(detail.licenseId)])
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to revoke product key'))
    } finally {
      setRevoking(false)
    }
  }

  const title = app ? `Product Keys — ${app.displayName}` : 'Product Keys'

  return (
    <Modal open={open} onClose={onClose} title={title} width={760}>
      <div className={styles.container}>
        {/* Top Action Bar */}
        <div className={styles.topBar}>
          <div className={styles.appContext}>
            <span>Application:</span>
            <span className={styles.appSlug}>{app?.appId}</span>
            <span>({licenses.length} {licenses.length === 1 ? 'key' : 'keys'})</span>
          </div>
          <div className={styles.topActions}>
            <Button
              size="sm"
              variant="secondary"
              type="button"
              onClick={() => app && void loadLicenses(app.appId)}
              disabled={loadingList}
            >
              <RefreshCw size={13} /> Refresh
            </Button>
            <Button
              size="sm"
              type="button"
              onClick={() => setShowIssueForm((prev) => !prev)}
            >
              <Plus size={14} /> {showIssueForm ? 'Hide Form' : 'Issue Product Key'}
            </Button>
          </div>
        </div>

        {/* One-time Plaintext Key Banner */}
        {issuedKey && (
          <div className={styles.secretBanner} role="status">
            <div className={styles.secretHeader}>
              <div className={styles.secretTitle}>
                <KeyRound size={16} />
                <span>Product Key Issued ({issuedKey.label || issuedKey.keyPrefix})</span>
              </div>
              <Button size="sm" variant="ghost" type="button" onClick={() => setIssuedKey(null)}>
                Dismiss
              </Button>
            </div>
            <div className={styles.secretWarning}>
              <AlertTriangle size={14} />
              <span>Copy this key now. For security, the plaintext key is hashed and will never be shown again.</span>
            </div>
            <div className={styles.secretRow}>
              <code className={styles.secretCode}>{issuedKey.productKey}</code>
              <Button size="sm" type="button" onClick={() => void handleCopyKey()}>
                <span className={[styles.morphText, copyMorphing ? styles.morphing : ''].filter(Boolean).join(' ')}>
                  {copiedKey ? <Check size={14} /> : <Copy size={14} />}
                  {copiedKey ? 'Copied' : 'Copy Key'}
                </span>
              </Button>
            </div>
          </div>
        )}

        {/* Issue Key Form */}
        {showIssueForm && (
          <form className={styles.formCard} onSubmit={(e) => void handleIssue(e)}>
            <h4 className={styles.sectionHeading}>Issue New Product Key</h4>
            <div className={styles.formGrid}>
              <div className={styles.field}>
                <label className={styles.label}>Label</label>
                <input
                  className={styles.input}
                  placeholder="e.g. SA Gallery Production"
                  value={issueLabel}
                  onChange={(e) => setIssueLabel(e.target.value)}
                />
              </div>
              <div className={styles.field}>
                <label className={styles.label}>Max Instances</label>
                <input
                  className={styles.input}
                  type="number"
                  min={1}
                  value={issueMaxInstances}
                  onChange={(e) => setIssueMaxInstances(e.target.value)}
                  required
                />
              </div>
              <div className={styles.field}>
                <label className={styles.label}>Expires At (optional)</label>
                <input
                  className={styles.input}
                  type="datetime-local"
                  value={issueExpiresAt}
                  onChange={(e) => setIssueExpiresAt(e.target.value)}
                />
                <span className={styles.hint}>Leave blank for perpetual key</span>
              </div>
              <div className={styles.field}>
                <label className={styles.label}>Lease TTL (seconds)</label>
                <input
                  className={styles.input}
                  type="number"
                  min={60}
                  value={issueLeaseTtl}
                  onChange={(e) => setIssueLeaseTtl(e.target.value)}
                />
                <span className={styles.hint}>Default 86400 (24h)</span>
              </div>
              <div className={[styles.field, styles.fieldFull].join(' ')}>
                <label className={styles.label}>Allowed Origins (comma or newline separated)</label>
                <textarea
                  className={styles.textarea}
                  rows={2}
                  placeholder="https://sa-gallery.example.com"
                  value={issueOrigins}
                  onChange={(e) => setIssueOrigins(e.target.value)}
                />
                <span className={styles.hint}>Leave empty to allow any origin</span>
              </div>
              <div className={[styles.field, styles.fieldFull].join(' ')}>
                <label className={styles.label}>Metadata JSON (optional)</label>
                <textarea
                  className={styles.textarea}
                  rows={2}
                  placeholder='{"tier": "pro", "features": ["uploads"]}'
                  value={issueMetadata}
                  onChange={(e) => setIssueMetadata(e.target.value)}
                />
              </div>
            </div>
            <div className={styles.formActions}>
              <Button size="sm" variant="secondary" type="button" onClick={() => setShowIssueForm(false)}>
                Cancel
              </Button>
              <Button size="sm" type="submit" loading={issuing}>
                Generate Key
              </Button>
            </div>
          </form>
        )}

        {/* Licenses List */}
        {loadingList ? (
          <div className={styles.empty}>Loading product keys...</div>
        ) : licenses.length === 0 ? (
          <div className={styles.empty}>
            No product keys issued for <strong>{app?.appId}</strong> yet. Click <strong>Issue Product Key</strong> to create one.
          </div>
        ) : (
          <div className={styles.list}>
            {licenses.map((lic) => {
              const isSelected = selectedId === lic.licenseId
              return (
                <div
                  key={lic.licenseId}
                  className={[styles.licenseCard, isSelected ? styles.licenseCardSelected : ''].filter(Boolean).join(' ')}
                >
                  <button
                    type="button"
                    className={styles.licenseSummary}
                    onClick={() => handleSelectLicense(lic.licenseId)}
                  >
                    <div className={styles.licenseMain}>
                      <div className={styles.licenseTitleRow}>
                        <span className={styles.keyPrefix}>{lic.keyPrefix}…</span>
                        <span className={styles.licenseLabel}>{lic.label || 'Untitled Key'}</span>
                        <Badge variant={getStatusVariant(lic.status)} dot>
                          {lic.status}
                        </Badge>
                      </div>
                      <div className={styles.licenseMeta}>
                        <span>Seats: {lic.activeInstances} / {lic.maxInstances}</span>
                        <span>Expires: {formatDate(lic.expiresAt)}</span>
                        <span>Last Verified: {formatDate(lic.lastVerifiedAt)}</span>
                        <span>
                          Origins: {lic.allowedOrigins.length > 0 ? lic.allowedOrigins.join(', ') : 'Any'}
                        </span>
                      </div>
                    </div>
                    <div className={styles.licenseRight}>
                      {isSelected ? <ChevronUp size={16} /> : <ChevronDown size={16} />}
                    </div>
                  </button>

                  {isSelected && (
                    <div className={styles.detailPanel}>
                      {loadingDetail || !detail || detail.licenseId !== lic.licenseId ? (
                        <div className={styles.detailLoading}>Loading license details & activations...</div>
                      ) : (
                        <>
                          {detail.status === 'Revoked' && (
                            <div className={styles.revokedNotice}>
                              Revoked on {formatDate(detail.revokedAt)}
                              {detail.revocationReason ? ` — Reason: ${detail.revocationReason}` : ''}
                            </div>
                          )}

                          {/* Active & Historical Seats */}
                          <div className={styles.detailSection}>
                            <div className={styles.detailHeader}>
                              <h5 className={styles.detailTitle}>
                                <Server size={14} />
                                Instance Activations ({detail.activations.length})
                              </h5>
                            </div>
                            {detail.activations.length === 0 ? (
                              <span className={styles.hint}>No instances have activated this key yet.</span>
                            ) : (
                              <div className={styles.activationList}>
                                {detail.activations.map((act) => (
                                  <div key={act.activationId} className={styles.activationRow}>
                                    <div className={styles.activationInfo}>
                                      <div className={styles.activationId}>
                                        <span>{act.instanceId}</span>
                                        <Badge variant={act.status === 'Active' ? 'green' : 'grey'}>
                                          {act.status}
                                        </Badge>
                                        {act.appVersion && (
                                          <Badge variant="blue">v{act.appVersion}</Badge>
                                        )}
                                      </div>
                                      <div className={styles.activationMeta}>
                                        <span>Origin: {act.origin || '—'}</span>
                                        <span>IP: {act.clientIp || '—'}</span>
                                        <span>Last Seen: {formatDate(act.lastSeenAt)}</span>
                                        <span>Lease Until: {formatDate(act.leaseExpiresAt)}</span>
                                      </div>
                                    </div>
                                    {act.status === 'Active' && (
                                      <Button
                                        size="sm"
                                        variant="secondary"
                                        type="button"
                                        loading={deactivatingId === act.activationId}
                                        onClick={() => void handleDeactivateSeat(act.activationId, act.instanceId)}
                                      >
                                        <Trash2 size={13} /> Deactivate Seat
                                      </Button>
                                    )}
                                  </div>
                                ))}
                              </div>
                            )}
                          </div>

                          {/* Edit Limits / Origins Form */}
                          <form className={styles.detailSection} onSubmit={(e) => void handleSaveEdit(e)}>
                            <h5 className={styles.detailTitle}>Edit Limits, Origins & Metadata</h5>
                            <div className={styles.formGrid}>
                              <div className={styles.field}>
                                <label className={styles.label}>Label</label>
                                <input
                                  className={styles.input}
                                  value={editLabel}
                                  onChange={(e) => setEditLabel(e.target.value)}
                                />
                              </div>
                              <div className={styles.field}>
                                <label className={styles.label}>Max Instances</label>
                                <input
                                  className={styles.input}
                                  type="number"
                                  min={1}
                                  value={editMaxInstances}
                                  onChange={(e) => setEditMaxInstances(e.target.value)}
                                  required
                                />
                              </div>
                              <div className={styles.field}>
                                <label className={styles.label}>Status</label>
                                <select
                                  className={styles.select}
                                  value={detail.status === 'Revoked' ? 'Revoked' : editStatus}
                                  disabled={detail.status === 'Revoked'}
                                  onChange={(e) => setEditStatus(e.target.value as 'Active' | 'Suspended')}
                                >
                                  <option value="Active">Active</option>
                                  <option value="Suspended">Suspended</option>
                                  {detail.status === 'Revoked' && <option value="Revoked">Revoked</option>}
                                </select>
                              </div>
                              <div className={styles.field}>
                                <label className={styles.label}>Lease TTL (seconds)</label>
                                <input
                                  className={styles.input}
                                  type="number"
                                  min={60}
                                  disabled={clearLeaseTtl}
                                  placeholder="Default server TTL"
                                  value={editLeaseTtl}
                                  onChange={(e) => setEditLeaseTtl(e.target.value)}
                                />
                                <label className={styles.inlineCheck}>
                                  <input
                                    type="checkbox"
                                    checked={clearLeaseTtl}
                                    onChange={(e) => setClearLeaseTtl(e.target.checked)}
                                  />
                                  Reset to server default TTL
                                </label>
                              </div>
                              <div className={[styles.field, styles.fieldFull].join(' ')}>
                                <label className={styles.label}>Expires At</label>
                                <input
                                  className={styles.input}
                                  type="datetime-local"
                                  disabled={clearExpiresAt}
                                  value={editExpiresAt}
                                  onChange={(e) => setEditExpiresAt(e.target.value)}
                                />
                                <label className={styles.inlineCheck}>
                                  <input
                                    type="checkbox"
                                    checked={clearExpiresAt}
                                    onChange={(e) => setClearExpiresAt(e.target.checked)}
                                  />
                                  Clear expiration (make perpetual)
                                </label>
                              </div>
                              <div className={[styles.field, styles.fieldFull].join(' ')}>
                                <label className={styles.label}>Allowed Origins (comma or newline separated)</label>
                                <textarea
                                  className={styles.textarea}
                                  rows={2}
                                  value={editOrigins}
                                  onChange={(e) => setEditOrigins(e.target.value)}
                                />
                              </div>
                              <div className={[styles.field, styles.fieldFull].join(' ')}>
                                <label className={styles.label}>Metadata JSON</label>
                                <textarea
                                  className={styles.textarea}
                                  rows={2}
                                  placeholder="{}"
                                  value={editMetadata}
                                  onChange={(e) => setEditMetadata(e.target.value)}
                                />
                              </div>
                            </div>
                            <div className={styles.formActions}>
                              <Button size="sm" type="submit" loading={savingEdit}>
                                Save Changes
                              </Button>
                            </div>
                          </form>

                          {/* Revoke Key Section */}
                          {detail.status !== 'Revoked' && (
                            <div className={styles.revokeBox}>
                              <div className={styles.detailHeader}>
                                <span className={styles.detailTitle}>
                                  <ShieldAlert size={14} /> Revoke Product Key
                                </span>
                                {!confirmRevoke && (
                                  <Button
                                    size="sm"
                                    variant="danger"
                                    type="button"
                                    onClick={() => setConfirmRevoke(true)}
                                  >
                                    Revoke Key
                                  </Button>
                                )}
                              </div>
                              {confirmRevoke && (
                                <>
                                  <span className={styles.hint}>
                                    Revoking is permanent and invalidates offline grace on the client&apos;s next verification check.
                                  </span>
                                  <div className={styles.revokeRow}>
                                    <input
                                      className={styles.input}
                                      placeholder="Optional revocation reason (e.g. Refunded / Compromised)"
                                      value={revokeReason}
                                      onChange={(e) => setRevokeReason(e.target.value)}
                                    />
                                    <Button
                                      size="sm"
                                      variant="secondary"
                                      type="button"
                                      onClick={() => setConfirmRevoke(false)}
                                    >
                                      Cancel
                                    </Button>
                                    <Button
                                      size="sm"
                                      variant="danger"
                                      type="button"
                                      loading={revoking}
                                      onClick={() => void handleRevoke()}
                                    >
                                      Confirm Revocation
                                    </Button>
                                  </div>
                                </>
                              )}
                            </div>
                          )}
                        </>
                      )}
                    </div>
                  )}
                </div>
              )
            })}
          </div>
        )}
      </div>
    </Modal>
  )
}
