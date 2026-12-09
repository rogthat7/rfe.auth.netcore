/* ─── Admin License Requests Approval Queue Panel ─────────────────────────── */
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import {
  AlertTriangle,
  Building2,
  Check,
  CheckCircle2,
  Clock,
  Copy,
  Globe,
  KeyRound,
  Mail,
  RefreshCw,
  Server,
  ShieldX,
  XCircle,
} from 'lucide-react'
import { toast } from 'sonner'

import { Button } from '../../components/ui/Button/Button'
import { Badge } from '../../components/ui/Badge/Badge'
import { licenseService } from '../../services/license.service'
import type { Application } from '../../types/application.types'
import type {
  ApproveLicenseRequestResponse,
  LicenseRequestSummary,
} from '../../types/license.types'
import styles from './LicenseRequestsPanel.module.css'

type StatusFilter = 'Pending' | 'Approved' | 'Rejected' | 'All'

interface LicenseRequestsPanelProps {
  apps: Application[]
  initialAppFilter?: string
  onPendingCountChange?: (count: number) => void
}

interface ApprovedBannerState {
  email: string
  result: ApproveLicenseRequestResponse
}

const STATUS_TABS: StatusFilter[] = ['Pending', 'Approved', 'Rejected', 'All']

function getApiErrorMessage(err: unknown, fallback: string): string {
  return (
    (err as { response?: { data?: { message?: string } } })?.response?.data?.message ??
    fallback
  )
}

function formatRelativeTime(iso: string): string {
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) return iso
  const diffMs = Date.now() - date.getTime()
  const diffMin = Math.floor(diffMs / 60_000)
  if (diffMin < 1) return 'Just now'
  if (diffMin < 60) return `${diffMin}m ago`
  const diffHours = Math.floor(diffMin / 60)
  if (diffHours < 24) return `${diffHours}h ago`
  const diffDays = Math.floor(diffHours / 24)
  if (diffDays < 7) return `${diffDays}d ago`
  return date.toLocaleDateString()
}

function formatDateTime(iso?: string | null): string {
  if (!iso) return '—'
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) return iso
  return date.toLocaleString()
}

function parseOriginsInput(raw: string): string[] {
  return raw
    .split(/[\n,]+/)
    .map((entry) => entry.trim())
    .filter(Boolean)
}

function getStatusBadgeVariant(status: string): 'orange' | 'green' | 'red' | 'grey' {
  const normalized = status.toLowerCase()
  if (normalized === 'approved') return 'green'
  if (normalized === 'rejected') return 'red'
  if (normalized === 'pending') return 'orange'
  return 'grey'
}

export function LicenseRequestsPanel({
  apps,
  initialAppFilter = '',
  onPendingCountChange,
}: LicenseRequestsPanelProps) {
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('Pending')
  const [appFilter, setAppFilter] = useState(initialAppFilter)
  const [requests, setRequests] = useState<LicenseRequestSummary[]>([])
  const [loading, setLoading] = useState(true)

  // Approve drawer state
  const [approvingRequest, setApprovingRequest] = useState<LicenseRequestSummary | null>(null)
  const [approveLabel, setApproveLabel] = useState('')
  const [approveMaxInstances, setApproveMaxInstances] = useState('1')
  const [approveAllowedOrigins, setApproveAllowedOrigins] = useState('')
  const [approveExpiresAt, setApproveExpiresAt] = useState('')
  const [approveLeaseTtl, setApproveLeaseTtl] = useState('86400')
  const [approveReviewNotes, setApproveReviewNotes] = useState('')
  const [approveSendEmail, setApproveSendEmail] = useState(true)
  const [submittingApprove, setSubmittingApprove] = useState(false)

  // One-time key banner after approval
  const [approvedBanner, setApprovedBanner] = useState<ApprovedBannerState | null>(null)
  const [copiedKey, setCopiedKey] = useState(false)
  const [copyMorphing, setCopyMorphing] = useState(false)

  // Reject inline + hold-to-reject state
  const [rejectingId, setRejectingId] = useState<string | null>(null)
  const [rejectReason, setRejectReason] = useState('')
  const [rejectSendEmail, setRejectSendEmail] = useState(true)
  const [holdingRejectId, setHoldingRejectId] = useState<string | null>(null)
  const [submittingRejectId, setSubmittingRejectId] = useState<string | null>(null)
  const [prefersReducedMotion, setPrefersReducedMotion] = useState(false)

  const holdTimerRef = useRef<number | null>(null)
  const timersRef = useRef<number[]>([])

  useEffect(() => {
    setAppFilter(initialAppFilter)
  }, [initialAppFilter])

  useEffect(() => {
    if (typeof window === 'undefined' || !window.matchMedia) return
    const mq = window.matchMedia('(prefers-reduced-motion: reduce)')
    const sync = () => setPrefersReducedMotion(mq.matches)
    sync()
    mq.addEventListener('change', sync)
    return () => mq.removeEventListener('change', sync)
  }, [])

  useEffect(() => {
    const timers = timersRef.current
    return () => {
      if (holdTimerRef.current !== null) {
        window.clearTimeout(holdTimerRef.current)
      }
      for (const timer of timers) {
        window.clearTimeout(timer)
      }
    }
  }, [])

  const syncPendingCount = useCallback(async () => {
    if (!onPendingCountChange) return
    try {
      const pending = await licenseService.listLicenseRequests('Pending')
      onPendingCountChange(pending.length)
    } catch {
      // Keep previous count if background refresh fails
    }
  }, [onPendingCountChange])

  const loadRequests = useCallback(async () => {
    setLoading(true)
    try {
      const statusArg = statusFilter === 'All' ? undefined : statusFilter
      const appArg = appFilter.trim() || undefined
      const items = await licenseService.listLicenseRequests(statusArg, appArg)
      setRequests(items)

      if (!appArg && statusFilter === 'Pending') {
        onPendingCountChange?.(items.length)
      } else {
        void syncPendingCount()
      }
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to load license requests'))
    } finally {
      setLoading(false)
    }
  }, [statusFilter, appFilter, onPendingCountChange, syncPendingCount])

  useEffect(() => {
    void loadRequests()
  }, [loadRequests])

  function openApproveDrawer(req: LicenseRequestSummary) {
    setRejectingId(null)
    cancelHoldReject()
    setApprovingRequest(req)
    const owner = req.organization?.trim() || req.requesterName.trim()
    setApproveLabel(`${owner} (${req.requesterEmail})`)
    setApproveMaxInstances(String(req.requestedMaxInstances || 1))
    setApproveAllowedOrigins(req.origin ?? '')
    setApproveExpiresAt('')
    setApproveLeaseTtl('86400')
    setApproveReviewNotes('')
    setApproveSendEmail(true)
  }

  function openRejectBox(req: LicenseRequestSummary) {
    if (rejectingId === req.requestId) {
      setRejectingId(null)
      cancelHoldReject()
      return
    }
    setApprovingRequest(null)
    cancelHoldReject()
    setRejectingId(req.requestId)
    setRejectReason('')
    setRejectSendEmail(true)
  }

  async function handleApproveSubmit(e: React.FormEvent) {
    e.preventDefault()
    if (!approvingRequest) return

    const maxSeats = Number.parseInt(approveMaxInstances, 10)
    if (Number.isNaN(maxSeats) || maxSeats < 1) {
      toast.error('Max instances must be at least 1.')
      return
    }

    const leaseTtl = approveLeaseTtl.trim()
      ? Number.parseInt(approveLeaseTtl, 10)
      : undefined
    if (leaseTtl !== undefined && (Number.isNaN(leaseTtl) || leaseTtl < 60)) {
      toast.error('Lease TTL must be at least 60 seconds.')
      return
    }

    let expiresAtIso: string | undefined
    if (approveExpiresAt.trim()) {
      const parsed = new Date(approveExpiresAt)
      if (Number.isNaN(parsed.getTime())) {
        toast.error('Expiration date is invalid.')
        return
      }
      expiresAtIso = parsed.toISOString()
    }

    setSubmittingApprove(true)
    try {
      const result = await licenseService.approveLicenseRequest(
        approvingRequest.requestId,
        {
          label: approveLabel.trim() || undefined,
          maxInstances: maxSeats,
          allowedOrigins: parseOriginsInput(approveAllowedOrigins),
          expiresAt: expiresAtIso,
          leaseTtlSeconds: leaseTtl,
          reviewNotes: approveReviewNotes.trim() || undefined,
          sendEmail: approveSendEmail,
        }
      )

      setApprovedBanner({
        email: approvingRequest.requesterEmail,
        result,
      })
      setCopiedKey(false)
      setApprovingRequest(null)
      toast.success('Request approved and Product Key issued.')
      await loadRequests()
    } catch (err) {
      toast.error(getApiErrorMessage(err, 'Failed to approve license request'))
    } finally {
      setSubmittingApprove(false)
    }
  }

  async function handleCopyIssuedKey() {
    if (!approvedBanner) return
    try {
      await navigator.clipboard.writeText(approvedBanner.result.license.productKey)
      setCopyMorphing(true)
      const t = window.setTimeout(() => {
        setCopiedKey(true)
        setCopyMorphing(false)
      }, 90)
      timersRef.current.push(t)
      toast.success('Product key copied to clipboard')
    } catch {
      toast.error('Clipboard access failed — copy the key manually')
    }
  }

  const executeReject = useCallback(
    async (req: LicenseRequestSummary) => {
      setHoldingRejectId(null)
      setSubmittingRejectId(req.requestId)
      try {
        await licenseService.rejectLicenseRequest(req.requestId, {
          reason: rejectReason.trim() || undefined,
          sendEmail: rejectSendEmail,
        })
        toast.success(`Request from ${req.requesterEmail} rejected`)
        setRejectingId(null)
        setRejectReason('')
        await loadRequests()
      } catch (err) {
        toast.error(getApiErrorMessage(err, 'Failed to reject license request'))
      } finally {
        setSubmittingRejectId(null)
      }
    },
    [rejectReason, rejectSendEmail, loadRequests]
  )

  function cancelHoldReject() {
    if (holdTimerRef.current !== null) {
      window.clearTimeout(holdTimerRef.current)
      holdTimerRef.current = null
    }
    setHoldingRejectId(null)
  }

  function startHoldReject(req: LicenseRequestSummary) {
    if (submittingRejectId === req.requestId) return
    if (prefersReducedMotion) {
      void executeReject(req)
      return
    }
    if (holdingRejectId === req.requestId) return
    setHoldingRejectId(req.requestId)
    holdTimerRef.current = window.setTimeout(() => {
      holdTimerRef.current = null
      void executeReject(req)
    }, 1500)
  }

  const activeTabIndex = useMemo(
    () => Math.max(0, STATUS_TABS.indexOf(statusFilter)),
    [statusFilter]
  )

  const clipPathByIndex: Record<number, string> = {
    0: 'inset(0 75% 0 0 round 6px)',
    1: 'inset(0 50% 0 25% round 6px)',
    2: 'inset(0 25% 0 50% round 6px)',
    3: 'inset(0 0 0 75% round 6px)',
  }

  return (
    <div className={styles.panel}>
      {/* Controls Bar */}
      <div className={styles.controlsBar}>
        {/* Status Filter Segmented Pills (clip-path duplicate label) */}
        <div className={styles.filterTabsWrap} role="tablist" aria-label="Filter by request status">
          <div className={styles.filterTabsTrack}>
            {STATUS_TABS.map((status) => (
              <button
                key={status}
                type="button"
                role="tab"
                aria-selected={statusFilter === status}
                className={styles.filterTabBtn}
                onClick={() => setStatusFilter(status)}
              >
                {status}
              </button>
            ))}
          </div>
          <div
            aria-hidden="true"
            className={styles.filterTabsOverlay}
            style={{ clipPath: clipPathByIndex[activeTabIndex] }}
          >
            {STATUS_TABS.map((status) => (
              <span key={status} className={styles.filterTabBtnActive}>
                {status}
              </span>
            ))}
          </div>
        </div>

        <div className={styles.rightControls}>
          <select
            className={styles.appSelect}
            aria-label="Filter by application"
            value={appFilter}
            onChange={(e) => setAppFilter(e.target.value)}
          >
            <option value="">All Applications</option>
            {apps.map((app) => (
              <option key={app.appId} value={app.appId}>
                {app.displayName} ({app.appId})
              </option>
            ))}
          </select>

          <Button
            size="sm"
            variant="secondary"
            type="button"
            onClick={() => void loadRequests()}
            disabled={loading}
          >
            <RefreshCw size={13} /> Refresh
          </Button>
        </div>
      </div>

      {/* One-time Plaintext Product Key Banner */}
      {approvedBanner && (
        <div className={styles.secretBanner} role="status">
          <div className={styles.secretHeader}>
            <div className={styles.secretTitle}>
              <KeyRound size={16} />
              <span>
                Approved &amp; Key Issued ({approvedBanner.result.license.label || approvedBanner.result.license.keyPrefix})
              </span>
            </div>
            <Button
              size="sm"
              variant="ghost"
              type="button"
              onClick={() => setApprovedBanner(null)}
            >
              Dismiss
            </Button>
          </div>

          <div
            className={
              approvedBanner.result.emailSent
                ? styles.emailSuccessNote
                : styles.emailFallbackNote
            }
          >
            {approvedBanner.result.emailSent ? (
              <>
                <CheckCircle2 size={14} />
                <span>Emailed to {approvedBanner.email}. Copy below if you also need a backup.</span>
              </>
            ) : (
              <>
                <AlertTriangle size={14} />
                <span>
                  Email service unavailable — copy and deliver this key manually to{' '}
                  {approvedBanner.email}.
                </span>
              </>
            )}
          </div>

          <div className={styles.secretRow}>
            <code className={styles.secretCode}>{approvedBanner.result.license.productKey}</code>
            <Button size="sm" type="button" onClick={() => void handleCopyIssuedKey()}>
              <span className={[styles.morphText, copyMorphing ? styles.morphing : ''].filter(Boolean).join(' ')}>
                {copiedKey ? <Check size={14} /> : <Copy size={14} />}
                {copiedKey ? 'Copied' : 'Copy Key'}
              </span>
            </Button>
          </div>
        </div>
      )}

      {/* Request Queue List */}
      {loading ? (
        <div className={styles.emptyState}>Loading license requests...</div>
      ) : requests.length === 0 ? (
        <div className={styles.emptyState}>
          No {statusFilter === 'All' ? '' : statusFilter.toLowerCase() + ' '}license requests
          {appFilter ? ` for ${appFilter}` : ''}.
        </div>
      ) : (
        <div className={styles.list}>
          {requests.map((req) => {
            const isPending = req.status.toLowerCase() === 'pending'
            const isApproving = approvingRequest?.requestId === req.requestId
            const isRejecting = rejectingId === req.requestId
            const isHolding = holdingRejectId === req.requestId
            const isSubmittingReject = submittingRejectId === req.requestId

            return (
              <div key={req.requestId} className={styles.requestCard}>
                <div className={styles.cardTop}>
                  <div className={styles.identityBlock}>
                    <div className={styles.nameRow}>
                      <span className={styles.requesterName}>{req.requesterName}</span>
                      <span className={styles.appBadge}>{req.appId}</span>
                      <Badge variant={getStatusBadgeVariant(req.status)} dot>
                        {req.status}
                      </Badge>
                    </div>
                    <div className={styles.contactRow}>
                      <span className={styles.metaChip}>
                        <Mail size={12} /> {req.requesterEmail}
                      </span>
                      {req.organization && (
                        <span className={styles.metaChip}>
                          <Building2 size={12} /> {req.organization}
                        </span>
                      )}
                      <span className={[styles.metaChip, styles.tabular].join(' ')} title={formatDateTime(req.createdAt)}>
                        <Clock size={12} /> {formatRelativeTime(req.createdAt)}
                      </span>
                    </div>
                  </div>

                  {isPending && (
                    <div className={styles.cardActions}>
                      <Button
                        size="sm"
                        type="button"
                        onClick={() =>
                          isApproving ? setApprovingRequest(null) : openApproveDrawer(req)
                        }
                      >
                        <KeyRound size={13} /> {isApproving ? 'Close Review' : 'Approve & Issue'}
                      </Button>
                      <Button
                        size="sm"
                        variant="secondary"
                        type="button"
                        onClick={() => openRejectBox(req)}
                      >
                        <XCircle size={13} /> {isRejecting ? 'Cancel' : 'Reject'}
                      </Button>
                    </div>
                  )}
                </div>

                {/* Request Specs */}
                <div className={styles.specsRow}>
                  <span className={[styles.specItem, styles.tabular].join(' ')}>
                    <strong>Seats:</strong> {req.requestedMaxInstances}
                  </span>
                  {req.instanceId && (
                    <span className={styles.specItem}>
                      <Server size={12} />
                      <code>{req.instanceId}</code>
                    </span>
                  )}
                  {req.origin && (
                    <span className={styles.specItem}>
                      <Globe size={12} />
                      <code>{req.origin}</code>
                    </span>
                  )}
                  {req.issuedKeyPrefix && (
                    <span className={styles.specItem}>
                      <KeyRound size={12} />
                      <code>{req.issuedKeyPrefix}…</code>
                    </span>
                  )}
                </div>

                {req.useCaseNotes && (
                  <p className={styles.useCaseNotes}>{req.useCaseNotes}</p>
                )}

                {!isPending && (req.reviewedAt || req.reviewNotes) && (
                  <div className={styles.reviewedMeta}>
                    {req.reviewedAt && (
                      <span className={styles.tabular}>
                        Reviewed {formatDateTime(req.reviewedAt)}
                      </span>
                    )}
                    {req.reviewNotes && <span>Notes: {req.reviewNotes}</span>}
                  </div>
                )}

                {/* Pre-filled Approve Drawer */}
                {isApproving && (
                  <form
                    className={styles.approveDrawer}
                    onSubmit={(e) => void handleApproveSubmit(e)}
                  >
                    <div className={styles.drawerTitle}>
                      <KeyRound size={14} />
                      <span>Approve Request &amp; Issue Product Key</span>
                    </div>

                    <div className={styles.drawerGrid}>
                      <div className={styles.field}>
                        <label className={styles.label}>License Label</label>
                        <input
                          className={styles.input}
                          value={approveLabel}
                          onChange={(e) => setApproveLabel(e.target.value)}
                          required
                        />
                      </div>

                      <div className={styles.field}>
                        <label className={styles.label}>Max Instances</label>
                        <input
                          className={[styles.input, styles.tabular].join(' ')}
                          type="number"
                          min={1}
                          value={approveMaxInstances}
                          onChange={(e) => setApproveMaxInstances(e.target.value)}
                          required
                        />
                      </div>

                      <div className={styles.field}>
                        <label className={styles.label}>Expires At (optional)</label>
                        <input
                          className={styles.input}
                          type="datetime-local"
                          value={approveExpiresAt}
                          onChange={(e) => setApproveExpiresAt(e.target.value)}
                        />
                      </div>

                      <div className={styles.field}>
                        <label className={styles.label}>Lease TTL (seconds)</label>
                        <input
                          className={[styles.input, styles.tabular].join(' ')}
                          type="number"
                          min={60}
                          value={approveLeaseTtl}
                          onChange={(e) => setApproveLeaseTtl(e.target.value)}
                        />
                      </div>

                      <div className={[styles.field, styles.fieldFull].join(' ')}>
                        <label className={styles.label}>
                          Allowed Origins (comma or newline separated — leave empty for any origin)
                        </label>
                        <textarea
                          className={styles.textarea}
                          rows={2}
                          placeholder="https://gallery.studio.com"
                          value={approveAllowedOrigins}
                          onChange={(e) => setApproveAllowedOrigins(e.target.value)}
                        />
                      </div>

                      <div className={[styles.field, styles.fieldFull].join(' ')}>
                        <label className={styles.label}>Review Notes (optional)</label>
                        <input
                          className={styles.input}
                          placeholder="Approved for production seats"
                          value={approveReviewNotes}
                          onChange={(e) => setApproveReviewNotes(e.target.value)}
                        />
                      </div>
                    </div>

                    <label className={styles.checkRow}>
                      <input
                        type="checkbox"
                        checked={approveSendEmail}
                        onChange={(e) => setApproveSendEmail(e.target.checked)}
                      />
                      <span>Send issued Product Key email notification to {req.requesterEmail}</span>
                    </label>

                    <div className={styles.drawerActions}>
                      <Button
                        size="sm"
                        variant="secondary"
                        type="button"
                        onClick={() => setApprovingRequest(null)}
                      >
                        Cancel
                      </Button>
                      <Button size="sm" type="submit" loading={submittingApprove}>
                        Issue Product Key
                      </Button>
                    </div>
                  </form>
                )}

                {/* Inline Hold-to-Reject Drawer */}
                {isRejecting && (
                  <div className={styles.rejectDrawer}>
                    <div className={styles.rejectHeader}>
                      <ShieldX size={14} />
                      <span>Reject License Request</span>
                    </div>

                    <input
                      className={styles.input}
                      placeholder="Optional rejection reason (shared if email enabled)"
                      value={rejectReason}
                      onChange={(e) => setRejectReason(e.target.value)}
                    />

                    <label className={styles.checkRow}>
                      <input
                        type="checkbox"
                        checked={rejectSendEmail}
                        onChange={(e) => setRejectSendEmail(e.target.checked)}
                      />
                      <span>Notify {req.requesterEmail} by email</span>
                    </label>

                    <div className={styles.rejectActions}>
                      <Button
                        size="sm"
                        variant="secondary"
                        type="button"
                        onClick={() => {
                          cancelHoldReject()
                          setRejectingId(null)
                        }}
                      >
                        Cancel
                      </Button>

                      <button
                        type="button"
                        disabled={isSubmittingReject}
                        className={[
                          styles.holdRejectBtn,
                          isHolding ? styles.holding : '',
                        ]
                          .filter(Boolean)
                          .join(' ')}
                        onPointerDown={(e) => {
                          if (e.button !== 0 && e.pointerType === 'mouse') return
                          e.currentTarget.setPointerCapture(e.pointerId)
                          startHoldReject(req)
                        }}
                        onPointerUp={() => cancelHoldReject()}
                        onPointerCancel={() => cancelHoldReject()}
                        onBlur={() => cancelHoldReject()}
                        onKeyDown={(e) => {
                          if ((e.key === ' ' || e.key === 'Enter') && !e.repeat) {
                            e.preventDefault()
                            startHoldReject(req)
                          }
                        }}
                        onKeyUp={(e) => {
                          if (e.key === ' ' || e.key === 'Enter') {
                            e.preventDefault()
                            cancelHoldReject()
                          }
                        }}
                      >
                        <span aria-hidden="true" className={styles.holdRejectFill} />
                        <span className={styles.holdRejectLabel}>
                          {isSubmittingReject
                            ? 'Rejecting...'
                            : prefersReducedMotion
                              ? 'Confirm Rejection'
                              : isHolding
                                ? 'Keep Holding to Reject...'
                                : 'Hold to Reject (1.5s)'}
                        </span>
                      </button>
                    </div>
                  </div>
                )}
              </div>
            )
          })}
        </div>
      )}
    </div>
  )
}
