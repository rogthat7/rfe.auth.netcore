/* ─── Public Self-Service License Request & Status Portal ────────────────── */
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import {
  ArrowRight,
  Building2,
  Check,
  CheckCircle2,
  Copy,
  Globe,
  KeyRound,
  Mail,
  RefreshCw,
  Search,
  Server,
  ShieldCheck,
  User,
} from 'lucide-react'
import { toast } from 'sonner'

import { AuthLayout } from '../../components/layout/AuthLayout/AuthLayout'
import { Button } from '../../components/ui/Button/Button'
import { applicationService } from '../../services/application.service'
import { licenseService } from '../../services/license.service'
import type { Application } from '../../types/application.types'
import type {
  LicenseRequestStatusResponse,
  SubmitLicenseRequestResponse,
} from '../../types/license.types'
import styles from './RequestLicense.module.css'

type PortalMode = 'request' | 'status'

interface StoredReceipt {
  requestId: string
  trackingCode: string
  email: string
}

const RECEIPT_STORAGE_KEY = 'rfe_license_request_receipt'

const LICENSING_STATS = [
  { value: 'Ed25519', label: 'Signed Offline Leases' },
  { value: '128-bit', label: 'Opaque Request Tracking' },
  { value: 'Zero Trust', label: 'Admin-Reviewed Key Issuance' },
]

function readStoredReceipt(): StoredReceipt | null {
  try {
    const raw = sessionStorage.getItem(RECEIPT_STORAGE_KEY)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Partial<StoredReceipt>
    if (!parsed.requestId) return null
    return {
      requestId: parsed.requestId,
      trackingCode: parsed.trackingCode ?? '',
      email: parsed.email ?? '',
    }
  } catch {
    return null
  }
}

function writeStoredReceipt(receipt: StoredReceipt) {
  try {
    sessionStorage.setItem(RECEIPT_STORAGE_KEY, JSON.stringify(receipt))
  } catch {
    // Ignore storage quota / privacy mode errors
  }
}

function getApiErrorMessage(err: unknown, fallback: string): string {
  return (
    (err as { response?: { data?: { message?: string } } })?.response?.data?.message ??
    fallback
  )
}

function formatDateTime(value?: string | null): string {
  if (!value) return '—'
  const date = new Date(value)
  if (Number.isNaN(date.getTime())) return value
  return date.toLocaleString()
}

export default function RequestLicense() {
  const [searchParams] = useSearchParams()
  const storedReceipt = useMemo(() => readStoredReceipt(), [])

  const initialAppIdParam = searchParams.get('appId')?.trim() ?? ''
  const initialInstanceId = searchParams.get('instanceId')?.trim() ?? ''
  const initialOrigin = searchParams.get('origin')?.trim() ?? ''
  const initialOrg = searchParams.get('org')?.trim() ?? ''
  const initialEmail = searchParams.get('email')?.trim() ?? storedReceipt?.email ?? ''
  const initialRequestId = searchParams.get('requestId')?.trim() ?? storedReceipt?.requestId ?? ''
  const initialTrackingCode =
    searchParams.get('trackingCode')?.trim() ?? storedReceipt?.trackingCode ?? ''
  const initialModeParam = searchParams.get('mode')?.trim().toLowerCase()

  const [mode, setMode] = useState<PortalMode>(
    initialModeParam === 'status' || Boolean(searchParams.get('requestId'))
      ? 'status'
      : 'request'
  )

  // Applications list
  const [apps, setApps] = useState<Application[]>([])
  const [loadingApps, setLoadingApps] = useState(true)

  // Request form state
  const [appId, setAppId] = useState(initialAppIdParam)
  const [requesterName, setRequesterName] = useState('')
  const [requesterEmail, setRequesterEmail] = useState(initialEmail)
  const [organization, setOrganization] = useState(initialOrg)
  const [instanceId, setInstanceId] = useState(initialInstanceId)
  const [origin, setOrigin] = useState(initialOrigin)
  const [requestedMaxInstances, setRequestedMaxInstances] = useState('1')
  const [useCaseNotes, setUseCaseNotes] = useState('')
  const [companyWebsite, setCompanyWebsite] = useState('') // honeypot

  // Submit + blur-bridge morph state
  const [submitting, setSubmitting] = useState(false)
  const [submitMorphing, setSubmitMorphing] = useState(false)
  const [submitLabel, setSubmitLabel] = useState<'idle' | 'submitting' | 'submitted'>('idle')
  const [receipt, setReceipt] = useState<SubmitLicenseRequestResponse | null>(null)

  // Copy blur-bridge state
  const [copiedField, setCopiedField] = useState<'requestId' | 'trackingCode' | null>(null)
  const [copyMorphField, setCopyMorphField] = useState<'requestId' | 'trackingCode' | null>(null)

  // Status lookup state
  const [statusRequestId, setStatusRequestId] = useState(initialRequestId)
  const [statusEmail, setStatusEmail] = useState(initialEmail)
  const [statusTrackingCode, setStatusTrackingCode] = useState(initialTrackingCode)
  const [checkingStatus, setCheckingStatus] = useState(false)
  const [statusResult, setStatusResult] = useState<LicenseRequestStatusResponse | null>(null)
  const [statusError, setStatusError] = useState<string | null>(null)

  const timersRef = useRef<number[]>([])
  const autoQueriedRef = useRef(false)

  useEffect(() => {
    const timers = timersRef.current
    return () => {
      for (const timer of timers) {
        window.clearTimeout(timer)
      }
    }
  }, [])

  useEffect(() => {
    let active = true
    async function loadApplications() {
      setLoadingApps(true)
      try {
        const list = await applicationService.getApplications()
        if (!active) return
        const activeApps = list.filter((item) => item.status === 'Active')
        const pool = activeApps.length > 0 ? activeApps : list
        setApps(pool)

        if (initialAppIdParam) {
          const matched = pool.find(
            (item) => item.appId.toLowerCase() === initialAppIdParam.toLowerCase()
          )
          if (matched) {
            setAppId(matched.appId)
          }
        } else if (pool.length > 0) {
          setAppId((current) => current || pool[0].appId)
        }
      } catch {
        if (!active) return
        // Non-fatal: keep deep-linked appId if provided
      } finally {
        if (active) setLoadingApps(false)
      }
    }
    void loadApplications()
    return () => {
      active = false
    }
  }, [initialAppIdParam])

  const matchedApp = useMemo(
    () =>
      apps.find((item) => item.appId.toLowerCase() === appId.trim().toLowerCase()) ?? null,
    [apps, appId]
  )

  const isDeepLinkedVerifiedApp = Boolean(
    initialAppIdParam &&
      matchedApp &&
      matchedApp.appId.toLowerCase() === initialAppIdParam.toLowerCase()
  )

  const runStatusLookup = useCallback(
    async (reqId: string, emailVal: string, codeVal: string, silent = false) => {
      const trimmedReqId = reqId.trim()
      const trimmedEmail = emailVal.trim()
      const trimmedCode = codeVal.trim()

      if (!trimmedReqId) {
        if (!silent) toast.error('Request ID is required.')
        return
      }
      if (!trimmedEmail && !trimmedCode) {
        if (!silent) toast.error('Provide either your requester email or tracking code.')
        return
      }

      setCheckingStatus(true)
      setStatusError(null)
      try {
        const data = await licenseService.getLicenseRequestStatus({
          requestId: trimmedReqId,
          email: trimmedEmail || undefined,
          trackingCode: trimmedCode || undefined,
        })
        setStatusResult(data)
        writeStoredReceipt({
          requestId: trimmedReqId,
          trackingCode: trimmedCode,
          email: trimmedEmail,
        })
      } catch (err) {
        const message = getApiErrorMessage(
          err,
          'No matching license request was found for those details.'
        )
        setStatusResult(null)
        setStatusError(message)
        if (!silent) {
          toast.error(message)
        }
      } finally {
        setCheckingStatus(false)
      }
    },
    []
  )

  // Auto-query when deep-linked directly to status mode with credentials
  useEffect(() => {
    if (autoQueriedRef.current) return
    if (
      mode === 'status' &&
      statusRequestId.trim() &&
      (statusTrackingCode.trim() || statusEmail.trim())
    ) {
      autoQueriedRef.current = true
      void runStatusLookup(statusRequestId, statusEmail, statusTrackingCode, true)
    }
  }, [mode, statusRequestId, statusEmail, statusTrackingCode, runStatusLookup])

  function triggerSubmitMorph(nextLabel: 'idle' | 'submitting' | 'submitted') {
    setSubmitMorphing(true)
    const t = window.setTimeout(() => {
      setSubmitLabel(nextLabel)
      setSubmitMorphing(false)
    }, 90)
    timersRef.current.push(t)
  }

  async function handleSubmit(e: React.FormEvent) {
    e.preventDefault()

    const trimmedAppId = appId.trim()
    const trimmedName = requesterName.trim()
    const trimmedEmail = requesterEmail.trim()
    const seats = Number.parseInt(requestedMaxInstances, 10)

    if (!trimmedAppId) {
      toast.error('Please select or specify an application.')
      return
    }
    if (trimmedName.length < 2) {
      toast.error('Please enter your full name (at least 2 characters).')
      return
    }
    if (!trimmedEmail || !trimmedEmail.includes('@')) {
      toast.error('Please enter a valid work email address.')
      return
    }
    if (Number.isNaN(seats) || seats < 1 || seats > 50) {
      toast.error('Requested instances must be between 1 and 50.')
      return
    }

    setSubmitting(true)
    triggerSubmitMorph('submitting')

    try {
      const created = await licenseService.submitLicenseRequest({
        appId: trimmedAppId,
        requesterName: trimmedName,
        requesterEmail: trimmedEmail,
        organization: organization.trim() || undefined,
        instanceId: instanceId.trim() || undefined,
        origin: origin.trim() || undefined,
        requestedMaxInstances: seats,
        useCaseNotes: useCaseNotes.trim() || undefined,
        companyWebsite: companyWebsite || undefined,
      })

      writeStoredReceipt({
        requestId: created.requestId,
        trackingCode: created.trackingCode,
        email: trimmedEmail,
      })

      setStatusRequestId(created.requestId)
      setStatusTrackingCode(created.trackingCode)
      setStatusEmail(trimmedEmail)
      setStatusResult(null)
      setStatusError(null)

      triggerSubmitMorph('submitted')
      const revealTimer = window.setTimeout(() => {
        setReceipt(created)
        setSubmitLabel('idle')
      }, 220)
      timersRef.current.push(revealTimer)

      toast.success('License request submitted. Save your tracking code.')
    } catch (err) {
      triggerSubmitMorph('idle')
      toast.error(getApiErrorMessage(err, 'Failed to submit license request'))
    } finally {
      setSubmitting(false)
    }
  }

  async function handleCopy(field: 'requestId' | 'trackingCode', value: string) {
    try {
      await navigator.clipboard.writeText(value)
      setCopyMorphField(field)
      const t1 = window.setTimeout(() => {
        setCopiedField(field)
        setCopyMorphField(null)
      }, 90)
      const t2 = window.setTimeout(() => {
        setCopiedField((curr) => (curr === field ? null : curr))
      }, 2200)
      timersRef.current.push(t1, t2)
      toast.success(
        field === 'trackingCode' ? 'Tracking code copied' : 'Request ID copied'
      )
    } catch {
      toast.error('Clipboard access failed — please copy manually')
    }
  }

  function handleSwitchToLiveStatus() {
    if (receipt) {
      setStatusRequestId(receipt.requestId)
      setStatusTrackingCode(receipt.trackingCode)
      setStatusEmail(requesterEmail.trim())
      setMode('status')
      void runStatusLookup(receipt.requestId, requesterEmail.trim(), receipt.trackingCode)
    } else {
      setMode('status')
    }
  }

  const buttonText =
    submitLabel === 'submitted'
      ? 'Request Submitted'
      : submitLabel === 'submitting'
        ? 'Submitting Request...'
        : 'Submit License Request'

  const statusNormalized = (statusResult?.status ?? '').toLowerCase()

  return (
    <AuthLayout
      subtitle="Licensing Portal"
      tagline="Self-service Product Key requests & live approval tracking for RFE client applications."
      stats={LICENSING_STATS}
      maxWidth={540}
    >
      <div className={styles.card}>
        <div className={styles.header}>
          <div className={styles.eyebrow}>
            <KeyRound size={13} />
            <span>Product Key Licensing</span>
          </div>
          <h1 className={styles.title}>
            {mode === 'request' ? 'Request License Access' : 'Track License Request'}
          </h1>
          <p className={styles.subtitle}>
            {mode === 'request'
              ? 'Submit your deployment details for administrator review. Approved keys can bind to your origin and instance seats.'
              : 'Check live review status using your Request ID and either your tracking code or email.'}
          </p>
        </div>

        {/* Segmented Mode Switcher (Emil Kowalski duplicate-label clip-path) */}
        <div className={styles.segmentedWrap} role="tablist" aria-label="Portal mode">
          <div className={styles.segmentedTrack}>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'request'}
              className={styles.segmentBtn}
              onClick={() => setMode('request')}
            >
              <KeyRound size={14} />
              <span>Request Key</span>
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={mode === 'status'}
              className={styles.segmentBtn}
              onClick={() => setMode('status')}
            >
              <Search size={14} />
              <span>Check Status</span>
            </button>
          </div>

          <div
            aria-hidden="true"
            className={[
              styles.segmentedOverlay,
              mode === 'status' ? styles.segmentedOverlayRight : styles.segmentedOverlayLeft,
            ].join(' ')}
          >
            <span className={styles.segmentBtnActive}>
              <KeyRound size={14} />
              <span>Request Key</span>
            </span>
            <span className={styles.segmentBtnActive}>
              <Search size={14} />
              <span>Check Status</span>
            </span>
          </div>
        </div>

        {mode === 'request' ? (
          receipt ? (
            <div className={styles.receiptCard} role="status">
              <div className={styles.receiptHead}>
                <div className={styles.receiptBadge}>
                  <CheckCircle2 size={16} />
                  <span>Request Queued for Review</span>
                </div>
                <span className={styles.pendingPill}>
                  <span className={styles.dotAmber} />
                  {receipt.status}
                </span>
              </div>

              <p className={styles.receiptNotice}>
                Save your one-time <strong>Tracking Code</strong> now. You will need it (or your
                email) alongside your Request ID to check approval status.
              </p>

              <div className={styles.receiptRows}>
                <div className={styles.receiptItem}>
                  <span className={styles.receiptLabel}>Application</span>
                  <div className={styles.receiptValueRow}>
                    <code className={styles.receiptCode}>{receipt.appId}</code>
                  </div>
                </div>

                <div className={styles.receiptItem}>
                  <span className={styles.receiptLabel}>Request ID</span>
                  <div className={styles.receiptValueRow}>
                    <code className={styles.receiptCode}>{receipt.requestId}</code>
                    <button
                      type="button"
                      className={styles.copyBtn}
                      onClick={() => void handleCopy('requestId', receipt.requestId)}
                    >
                      <span
                        className={[
                          styles.morphText,
                          copyMorphField === 'requestId' ? styles.morphing : '',
                        ]
                          .filter(Boolean)
                          .join(' ')}
                      >
                        {copiedField === 'requestId' ? <Check size={13} /> : <Copy size={13} />}
                        {copiedField === 'requestId' ? 'Copied' : 'Copy'}
                      </span>
                    </button>
                  </div>
                </div>

                <div className={styles.receiptItem}>
                  <span className={styles.receiptLabel}>One-Time Tracking Code</span>
                  <div className={styles.receiptValueRow}>
                    <code className={styles.receiptCode}>{receipt.trackingCode}</code>
                    <button
                      type="button"
                      className={styles.copyBtn}
                      onClick={() => void handleCopy('trackingCode', receipt.trackingCode)}
                    >
                      <span
                        className={[
                          styles.morphText,
                          copyMorphField === 'trackingCode' ? styles.morphing : '',
                        ]
                          .filter(Boolean)
                          .join(' ')}
                      >
                        {copiedField === 'trackingCode' ? <Check size={13} /> : <Copy size={13} />}
                        {copiedField === 'trackingCode' ? 'Copied' : 'Copy'}
                      </span>
                    </button>
                  </div>
                </div>
              </div>

              <div className={styles.receiptMeta}>
                <span>Submitted {formatDateTime(receipt.createdAt)}</span>
              </div>

              <div className={styles.receiptActions}>
                <Button
                  type="button"
                  variant="secondary"
                  size="sm"
                  onClick={() => setReceipt(null)}
                >
                  New Request
                </Button>
                <Button type="button" size="sm" onClick={handleSwitchToLiveStatus}>
                  <span>Check Live Status</span>
                  <ArrowRight size={14} />
                </Button>
              </div>
            </div>
          ) : (
            <form className={styles.form} onSubmit={(e) => void handleSubmit(e)} noValidate>
              {/* Honeypot field — hidden from humans & screen readers */}
              <div className={styles.honeypot} aria-hidden="true">
                <label htmlFor="companyWebsite">Company Website</label>
                <input
                  id="companyWebsite"
                  name="companyWebsite"
                  type="text"
                  tabIndex={-1}
                  autoComplete="off"
                  value={companyWebsite}
                  onChange={(e) => setCompanyWebsite(e.target.value)}
                />
              </div>

              <div className={styles.field}>
                <div className={styles.labelRow}>
                  <label className={styles.label} htmlFor="req-appId">
                    Application
                  </label>
                  {isDeepLinkedVerifiedApp && (
                    <span className={styles.verifiedAppBadge}>
                      <ShieldCheck size={12} />
                      <span>{matchedApp?.appId}</span>
                    </span>
                  )}
                </div>
                {apps.length > 0 ? (
                  <select
                    id="req-appId"
                    className={styles.select}
                    value={appId}
                    onChange={(e) => setAppId(e.target.value)}
                    disabled={loadingApps}
                    required
                  >
                    {!matchedApp && appId && (
                      <option value={appId}>{appId}</option>
                    )}
                    {apps.map((app) => (
                      <option key={app.appId} value={app.appId}>
                        {app.displayName} ({app.appId})
                      </option>
                    ))}
                  </select>
                ) : (
                  <input
                    id="req-appId"
                    className={styles.input}
                    placeholder="e.g. sa-gallery"
                    value={appId}
                    onChange={(e) => setAppId(e.target.value)}
                    required
                  />
                )}
              </div>

              <div className={styles.gridTwo}>
                <div className={styles.field}>
                  <label className={styles.label} htmlFor="req-name">
                    Your Name
                  </label>
                  <div className={styles.inputWrap}>
                    <span className={styles.inputIcon}><User size={15} /></span>
                    <input
                      id="req-name"
                      className={[styles.input, styles.withIcon].join(' ')}
                      placeholder="Jane Doe"
                      value={requesterName}
                      onChange={(e) => setRequesterName(e.target.value)}
                      required
                    />
                  </div>
                </div>

                <div className={styles.field}>
                  <label className={styles.label} htmlFor="req-email">
                    Work Email
                  </label>
                  <div className={styles.inputWrap}>
                    <span className={styles.inputIcon}><Mail size={15} /></span>
                    <input
                      id="req-email"
                      type="email"
                      className={[styles.input, styles.withIcon].join(' ')}
                      placeholder="jane@studio.com"
                      value={requesterEmail}
                      onChange={(e) => setRequesterEmail(e.target.value)}
                      required
                    />
                  </div>
                </div>
              </div>

              <div className={styles.gridTwo}>
                <div className={styles.field}>
                  <label className={styles.label} htmlFor="req-org">
                    Organization <span className={styles.optional}>(optional)</span>
                  </label>
                  <div className={styles.inputWrap}>
                    <span className={styles.inputIcon}><Building2 size={15} /></span>
                    <input
                      id="req-org"
                      className={[styles.input, styles.withIcon].join(' ')}
                      placeholder="Studio Alpha"
                      value={organization}
                      onChange={(e) => setOrganization(e.target.value)}
                    />
                  </div>
                </div>

                <div className={styles.field}>
                  <label className={styles.label} htmlFor="req-seats">
                    Instance Seats
                  </label>
                  <input
                    id="req-seats"
                    type="number"
                    min={1}
                    max={50}
                    className={[styles.input, styles.tabular].join(' ')}
                    value={requestedMaxInstances}
                    onChange={(e) => setRequestedMaxInstances(e.target.value)}
                    required
                  />
                </div>
              </div>

              <div className={styles.gridTwo}>
                <div className={styles.field}>
                  <label className={styles.label} htmlFor="req-instanceId">
                    Instance ID <span className={styles.optional}>(optional)</span>
                  </label>
                  <div className={styles.inputWrap}>
                    <span className={styles.inputIcon}><Server size={15} /></span>
                    <input
                      id="req-instanceId"
                      className={[styles.input, styles.withIcon, styles.monoInput].join(' ')}
                      placeholder="sa-gallery-prod-01"
                      value={instanceId}
                      onChange={(e) => setInstanceId(e.target.value)}
                    />
                  </div>
                </div>

                <div className={styles.field}>
                  <label className={styles.label} htmlFor="req-origin">
                    Deployment Origin <span className={styles.optional}>(optional)</span>
                  </label>
                  <div className={styles.inputWrap}>
                    <span className={styles.inputIcon}><Globe size={15} /></span>
                    <input
                      id="req-origin"
                      type="url"
                      className={[styles.input, styles.withIcon].join(' ')}
                      placeholder="https://gallery.studio.com"
                      value={origin}
                      onChange={(e) => setOrigin(e.target.value)}
                    />
                  </div>
                </div>
              </div>

              <div className={styles.field}>
                <label className={styles.label} htmlFor="req-notes">
                  Deployment Context / Notes <span className={styles.optional}>(optional)</span>
                </label>
                <textarea
                  id="req-notes"
                  rows={2}
                  className={styles.textarea}
                  placeholder="Production deployment for client proofing..."
                  value={useCaseNotes}
                  onChange={(e) => setUseCaseNotes(e.target.value)}
                />
              </div>

              <Button type="submit" fullWidth loading={submitting}>
                <span
                  className={[
                    styles.morphText,
                    submitMorphing ? styles.morphing : '',
                  ]
                    .filter(Boolean)
                    .join(' ')}
                >
                  {buttonText}
                </span>
              </Button>
            </form>
          )
        ) : (
          <div className={styles.statusSection}>
            <form
              className={styles.form}
              onSubmit={(e) => {
                e.preventDefault()
                void runStatusLookup(statusRequestId, statusEmail, statusTrackingCode)
              }}
              noValidate
            >
              <div className={styles.field}>
                <label className={styles.label} htmlFor="status-requestId">
                  Request ID
                </label>
                <input
                  id="status-requestId"
                  className={[styles.input, styles.monoInput].join(' ')}
                  placeholder="3fa85f64-5717-4562-b3fc-2c963f66afa6"
                  value={statusRequestId}
                  onChange={(e) => setStatusRequestId(e.target.value)}
                  required
                />
              </div>

              <div className={styles.gridTwo}>
                <div className={styles.field}>
                  <label className={styles.label} htmlFor="status-trackingCode">
                    Tracking Code
                  </label>
                  <input
                    id="status-trackingCode"
                    className={[styles.input, styles.monoInput].join(' ')}
                    placeholder="rfe_req_..."
                    value={statusTrackingCode}
                    onChange={(e) => setStatusTrackingCode(e.target.value)}
                  />
                </div>

                <div className={styles.field}>
                  <label className={styles.label} htmlFor="status-email">
                    Or Requester Email
                  </label>
                  <input
                    id="status-email"
                    type="email"
                    className={styles.input}
                    placeholder="jane@studio.com"
                    value={statusEmail}
                    onChange={(e) => setStatusEmail(e.target.value)}
                  />
                </div>
              </div>

              <Button type="submit" fullWidth loading={checkingStatus}>
                <RefreshCw size={15} />
                <span>Lookup Request Status</span>
              </Button>
            </form>

            {statusError && (
              <div className={styles.statusError} role="alert">
                {statusError}
              </div>
            )}

            {statusResult && (
              <div className={styles.statusCard} role="status">
                <div className={styles.statusCardHead}>
                  <div>
                    <div className={styles.statusAppSlug}>{statusResult.appId}</div>
                    {statusResult.organization && (
                      <div className={styles.statusOrg}>{statusResult.organization}</div>
                    )}
                  </div>
                  <span
                    className={[
                      styles.statusBadge,
                      statusNormalized === 'approved'
                        ? styles.statusApproved
                        : statusNormalized === 'rejected'
                          ? styles.statusRejected
                          : styles.statusPending,
                    ].join(' ')}
                  >
                    <span
                      className={[
                        styles.statusDot,
                        statusNormalized === 'approved'
                          ? styles.dotEmerald
                          : statusNormalized === 'rejected'
                            ? styles.dotRed
                            : styles.dotAmber,
                      ].join(' ')}
                    />
                    {statusResult.status}
                  </span>
                </div>

                <div className={styles.statusMetaGrid}>
                  <div className={styles.statusMetaItem}>
                    <span className={styles.statusMetaLabel}>Requested Seats</span>
                    <span className={[styles.statusMetaValue, styles.tabular].join(' ')}>
                      {statusResult.requestedMaxInstances}
                    </span>
                  </div>
                  <div className={styles.statusMetaItem}>
                    <span className={styles.statusMetaLabel}>Submitted</span>
                    <span className={[styles.statusMetaValue, styles.tabular].join(' ')}>
                      {formatDateTime(statusResult.createdAt)}
                    </span>
                  </div>
                  {statusResult.reviewedAt && (
                    <div className={styles.statusMetaItem}>
                      <span className={styles.statusMetaLabel}>Reviewed</span>
                      <span className={[styles.statusMetaValue, styles.tabular].join(' ')}>
                        {formatDateTime(statusResult.reviewedAt)}
                      </span>
                    </div>
                  )}
                </div>

                {statusNormalized === 'pending' && (
                  <div className={styles.statusNoticePending}>
                    Your request is waiting for administrator approval. Refresh anytime to check
                    for updates.
                  </div>
                )}

                {statusNormalized === 'approved' && (
                  <div className={styles.statusNoticeApproved}>
                    <div className={styles.approvedTitle}>Request Approved</div>
                    {statusResult.issuedKeyPrefix && (
                      <div className={styles.prefixRow}>
                        <span>Issued Key Prefix:</span>
                        <code className={styles.prefixCode}>{statusResult.issuedKeyPrefix}…</code>
                      </div>
                    )}
                    <p className={styles.noticeBody}>
                      For security, full plaintext product keys are never stored or exposed on this
                      status endpoint. Check your inbox for the issued key email, or contact your
                      RFE Auth vendor administrator if email delivery was disabled.
                    </p>
                  </div>
                )}

                {statusNormalized === 'rejected' && (
                  <div className={styles.statusNoticeRejected}>
                    <div className={styles.rejectedTitle}>Request Declined</div>
                    <p className={styles.noticeBody}>
                      {statusResult.reviewNotes || 'No additional review notes were provided.'}
                    </p>
                  </div>
                )}

                {statusNormalized === 'approved' && statusResult.reviewNotes && (
                  <div className={styles.reviewNotesBox}>
                    <span className={styles.statusMetaLabel}>Reviewer Notes</span>
                    <p className={styles.noticeBody}>{statusResult.reviewNotes}</p>
                  </div>
                )}
              </div>
            )}
          </div>
        )}

        <div className={styles.footer}>
          <span>Administrator?</span>{' '}
          <Link to="/login">Sign in to Console →</Link>
        </div>
      </div>
    </AuthLayout>
  )
}
