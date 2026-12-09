/* ─── Applications Page ───────────────────────────────────────────────────── */
import { useState, useEffect, useMemo } from 'react'
import { useSearchParams } from 'react-router-dom'
import {
  AppWindow,
  Plus,
  Users,
  Activity,
  Shield,
  Trash2,
  KeyRound,
  Inbox,
  AlertTriangle,
} from 'lucide-react'
import { Modal }  from '../../components/ui/Modal/Modal'
import { Button } from '../../components/ui/Button/Button'
import { Badge }  from '../../components/ui/Badge/Badge'
import { applicationService } from '../../services/application.service'
import { licenseService } from '../../services/license.service'
import type { Application } from '../../types/application.types'
import { LicenseModal } from './LicenseModal'
import { LicenseRequestsPanel } from './LicenseRequestsPanel'
import { toast } from 'sonner'
import styles from './Applications.module.css'

type ActiveTab = 'apps' | 'requests'

const ROLE_BADGE_MAP: Record<string, 'blue'|'indigo'|'orange'|'grey'> = {
  // rfe-auth
  Admin: 'orange', 'app-user': 'indigo', 'auth-user': 'blue',
  // rfe-glam
  Labourer: 'blue', JobCreator: 'indigo', PanchayatAdmin: 'grey',
  // legacy aliases
  Laborer: 'blue', Employer: 'indigo',
}

const getAppColor = (appId: string) => {
  if (appId === 'rfe-auth') return 'blue'
  if (appId === 'rfe-admin') return 'orange'
  if (appId.includes('fish')) return 'indigo'
  return 'cyan'
}

export default function Applications() {
  const [searchParams, setSearchParams] = useSearchParams()
  const initialTab: ActiveTab =
    searchParams.get('tab')?.toLowerCase() === 'requests' ? 'requests' : 'apps'
  const initialAppParam = searchParams.get('app')?.trim() ?? ''

  const [activeTab, setActiveTab] = useState<ActiveTab>(initialTab)
  const [requestsAppFilter, setRequestsAppFilter] = useState(initialAppParam)
  const [pendingCount, setPendingCount] = useState(0)
  const [pendingByApp, setPendingByApp] = useState<Record<string, number>>({})

  const [modalOpen, setModalOpen] = useState(false)
  const [selectedLicenseApp, setSelectedLicenseApp] = useState<Application | null>(null)
  const [apps, setApps] = useState<Application[]>([])
  const [loading, setLoading] = useState(true)
  const [registering, setRegistering] = useState(false)
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null)
  const [deletingId, setDeletingId] = useState<string | null>(null)

  // Form state
  const [appId, setAppId] = useState('')
  const [displayName, setDisplayName] = useState('')
  const [description, setDescription] = useState('')
  const [allowedRoles, setAllowedRoles] = useState<string[]>([])
  const [webhookUrl, setWebhookUrl] = useState('')

  async function loadApps() {
    setLoading(true)
    try {
      const data = await applicationService.getApplications()
      setApps(data)
    } catch {
      toast.error('Failed to load applications')
    } finally {
      setLoading(false)
    }
  }

  async function loadPendingSummary() {
    try {
      const pending = await licenseService.listLicenseRequests('Pending')
      setPendingCount(pending.length)
      const grouped: Record<string, number> = {}
      for (const req of pending) {
        const key = req.appId.toLowerCase()
        grouped[key] = (grouped[key] ?? 0) + 1
      }
      setPendingByApp(grouped)
    } catch {
      // Non-fatal if pending badge count fails
    }
  }

  useEffect(() => {
    void loadApps()
    void loadPendingSummary()
  }, [])

  // Sync URL query params changes (e.g. browser back/forward)
  useEffect(() => {
    const tabParam = searchParams.get('tab')?.toLowerCase()
    const appParam = searchParams.get('app')?.trim() ?? ''
    if (tabParam === 'requests') {
      setActiveTab('requests')
      setRequestsAppFilter(appParam)
    } else if (tabParam === 'apps') {
      setActiveTab('apps')
    }
  }, [searchParams])

  function switchTab(nextTab: ActiveTab, filterApp = '') {
    setActiveTab(nextTab)
    const nextParams = new URLSearchParams(searchParams)
    if (nextTab === 'requests') {
      nextParams.set('tab', 'requests')
      if (filterApp) {
        nextParams.set('app', filterApp)
      } else {
        nextParams.delete('app')
      }
      setRequestsAppFilter(filterApp)
    } else {
      nextParams.delete('tab')
      nextParams.delete('app')
    }
    setSearchParams(nextParams, { replace: true })
  }

  async function handleRegister(e: React.FormEvent) {
    e.preventDefault()
    if (!appId.trim() || !displayName.trim()) {
      toast.error('App ID and Display Name are required')
      return
    }
    setRegistering(true)
    try {
      await applicationService.createApplication({
        appId: appId.trim().toLowerCase(),
        displayName: displayName.trim(),
        description: description.trim(),
        allowedRoles: allowedRoles as never[],
        webhookUrl: webhookUrl.trim()
      })
      toast.success('Application registered successfully')
      setModalOpen(false)
      // reset form
      setAppId('')
      setDisplayName('')
      setDescription('')
      setAllowedRoles([])
      setWebhookUrl('')
      void loadApps()
    } catch (err: unknown) {
      const msg =
        (err as { response?: { data?: { message?: string } } })?.response?.data?.message ??
        'Failed to register application'
      toast.error(msg)
    } finally {
      setRegistering(false)
    }
  }

  async function executeDelete(id: string) {
    setDeletingId(id)
    try {
      await applicationService.deleteApplication(id)
      toast.success('Application deleted successfully')
      setConfirmDeleteId(null)
      void loadApps()
    } catch (err: unknown) {
      const msg = (err as { response?: { data?: { message?: string } } })?.response?.data?.message ?? 'Failed to delete application'
      toast.error(msg)
    } finally {
      setDeletingId(null)
    }
  }

  const handleRoleToggle = (role: string) => {
    setAllowedRoles(prev => 
      prev.includes(role) ? prev.filter(r => r !== role) : [...prev, role]
    )
  }

  const totalUsers = useMemo(
    () => apps.reduce((sum, a) => sum + a.userCount, 0),
    [apps]
  )
  const totalSessions = useMemo(
    () => apps.reduce((sum, a) => sum + (a.activeSessionCount || 0), 0),
    [apps]
  )

  return (
    <div className={styles.page}>
      {/* Header */}
      <div className={styles.header}>
        <div>
          <h2 className={styles.title}>Registered Applications</h2>
          <p className={styles.subtitle}>
            Manage client applications, product keys, and incoming license requests
          </p>
        </div>
        <div className={styles.headerRight}>
          {/* Segmented Tab Bar (Emil Kowalski clip-path duplicate-label) */}
          <div className={styles.tabsWrap} role="tablist" aria-label="Applications sections">
            <div className={styles.tabsTrack}>
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'apps'}
                className={styles.tabBtn}
                onClick={() => switchTab('apps')}
              >
                <AppWindow size={14} />
                <span>Applications</span>
              </button>
              <button
                type="button"
                role="tab"
                aria-selected={activeTab === 'requests'}
                className={styles.tabBtn}
                onClick={() => switchTab('requests', requestsAppFilter)}
              >
                <Inbox size={14} />
                <span>License Requests</span>
                {pendingCount > 0 && (
                  <span className={styles.pendingCountBadge}>{pendingCount}</span>
                )}
              </button>
            </div>
            <div
              aria-hidden="true"
              className={[
                styles.tabsOverlay,
                activeTab === 'requests' ? styles.tabsOverlayRight : styles.tabsOverlayLeft,
              ].join(' ')}
            >
              <span className={styles.tabBtnActive}>
                <AppWindow size={14} />
                <span>Applications</span>
              </span>
              <span className={styles.tabBtnActive}>
                <Inbox size={14} />
                <span>License Requests</span>
                {pendingCount > 0 && (
                  <span className={styles.pendingCountBadgeActive}>{pendingCount}</span>
                )}
              </span>
            </div>
          </div>

          {activeTab === 'apps' && (
            <Button onClick={() => setModalOpen(true)}>
              <Plus size={16} /> Register New App
            </Button>
          )}
        </div>
      </div>

      {activeTab === 'requests' ? (
        <LicenseRequestsPanel
          apps={apps}
          initialAppFilter={requestsAppFilter}
          onPendingCountChange={(count) => {
            setPendingCount(count)
            void loadPendingSummary()
          }}
        />
      ) : (
        <>
          {/* Summary chips */}
          <div className={styles.summary}>
            <span className={[styles.chip, styles.tabular].join(' ')}>
              <AppWindow size={13} /> Total Apps: {apps.length}
            </span>
            <span className={[styles.chip, styles.tabular].join(' ')}>
              <Users size={13} /> Total Users: {totalUsers}
            </span>
            <span className={[styles.chip, styles.tabular].join(' ')}>
              <Activity size={13} /> Active Sessions: {totalSessions}
            </span>
          </div>

          {/* App Cards Grid */}
          <div className={styles.grid}>
            {loading ? (
              <div className={styles.loading}>Loading applications...</div>
            ) : (
              apps.map((app) => {
                const color = getAppColor(app.appId)
                const appPending = pendingByApp[app.appId.toLowerCase()] ?? 0
                const isConfirmingDelete = confirmDeleteId === app.appId
                return (
                  <div
                    key={app.appId}
                    className={[styles.card, styles[`card_${color}`], app.status === 'Inactive' ? styles.inactive : ''].filter(Boolean).join(' ')}
                  >
                    <div className={styles.cardHeader}>
                      <div className={[styles.appIcon, styles[`icon_${color}`]].join(' ')}>
                        <AppWindow size={20} />
                      </div>
                      <div className={styles.appMeta}>
                        <span className={styles.appId}>{app.appId}</span>
                        <span className={[styles.statusDot, app.status === 'Active' ? styles.dotActive : styles.dotInactive].join(' ')} />
                      </div>
                      {appPending > 0 && (
                        <button
                          type="button"
                          className={styles.cardPendingBadge}
                          onClick={() => switchTab('requests', app.appId)}
                          title={`Review ${appPending} pending license request(s)`}
                        >
                          {appPending} Pending
                        </button>
                      )}
                    </div>

                    <h4 style={{ margin: '8px 0 4px', fontSize: '1.1rem', fontWeight: 600 }}>{app.displayName}</h4>
                    <p className={styles.appDesc}>{app.description || 'No description provided.'}</p>

                    <div className={styles.mono}>app_id: {app.appId}</div>

                    <div className={styles.stats}>
                      <div className={[styles.stat, styles.tabular].join(' ')}><Users size={13} /> {app.userCount.toLocaleString()} Users</div>
                      <div className={[styles.stat, styles.tabular].join(' ')}><Activity size={13} /> {app.activeSessionCount ?? 0} Sessions</div>
                      <div className={[styles.stat, styles.tabular].join(' ')}><Shield size={13} /> {app.allowedRoles.length} Roles</div>
                    </div>

                    <div className={styles.roles}>
                      {app.allowedRoles.length > 0
                        ? app.allowedRoles.map((r) => (
                            <Badge key={r} variant={ROLE_BADGE_MAP[r] ?? 'grey'}>{r}</Badge>
                          ))
                        : <span className={styles.noRoles}>Not configured</span>
                      }
                    </div>

                    <div className={styles.cardActions}>
                      <Button size="sm" disabled={app.status === 'Inactive'}>View Users</Button>
                      <Button size="sm" variant="secondary" onClick={() => setSelectedLicenseApp(app)}>
                        <KeyRound size={13} /> Product Keys
                      </Button>
                      <Button
                        size="sm"
                        variant="secondary"
                        onClick={() =>
                          setConfirmDeleteId(isConfirmingDelete ? null : app.appId)
                        }
                        disabled={app.appId === 'rfe-auth'}
                      >
                        <Trash2 size={13} /> {isConfirmingDelete ? 'Cancel' : 'Delete'}
                      </Button>
                    </div>

                    {isConfirmingDelete && (
                      <div className={styles.inlineConfirm} role="alert">
                        <div className={styles.inlineConfirmText}>
                          <AlertTriangle size={14} />
                          <span>
                            Delete <strong>{app.appId}</strong>? Apps with keys or requests cannot be removed.
                          </span>
                        </div>
                        <div className={styles.inlineConfirmActions}>
                          <Button
                            size="sm"
                            variant="secondary"
                            type="button"
                            onClick={() => setConfirmDeleteId(null)}
                          >
                            Keep
                          </Button>
                          <Button
                            size="sm"
                            variant="danger"
                            type="button"
                            loading={deletingId === app.appId}
                            onClick={() => void executeDelete(app.appId)}
                          >
                            Confirm Delete
                          </Button>
                        </div>
                      </div>
                    )}
                  </div>
                )
              })
            )}

            {/* Register New App card */}
            <button className={styles.addCard} onClick={() => setModalOpen(true)}>
              <div className={styles.addIcon}><Plus size={24} /></div>
              <span className={styles.addLabel}>Register New Application</span>
              <span className={styles.addSub}>Add a new client app to use RFE Auth API</span>
            </button>
          </div>
        </>
      )}

      {/* Register Modal */}
      <Modal open={modalOpen} onClose={() => setModalOpen(false)} title="Register Application">
        <form className={styles.modalForm} onSubmit={handleRegister}>
          <div className={styles.field}>
            <label>App ID</label>
            <input 
              className={styles.input} 
              placeholder="e.g. rfe-portal" 
              value={appId}
              onChange={(e) => setAppId(e.target.value)}
              pattern="^[a-z0-9-]+$"
              title="Lowercase letters, numbers, hyphens only"
              required
            />
            <span className={styles.hint}>Lowercase letters, numbers, hyphens only</span>
          </div>
          <div className={styles.field}>
            <label>Display Name</label>
            <input 
              className={styles.input} 
              placeholder="e.g. Community Portal" 
              value={displayName}
              onChange={(e) => setDisplayName(e.target.value)}
              required
            />
          </div>
          <div className={styles.field}>
            <label>Description</label>
            <textarea 
              className={styles.textarea} 
              rows={2} 
              placeholder="Brief description…" 
              value={description}
              onChange={(e) => setDescription(e.target.value)}
            />
          </div>
          <div className={styles.field}>
            <label>Allowed Roles</label>
            <div className={styles.checkboxGroup}>
              <span className={styles.hint} style={{ marginBottom: 4 }}>rfe-auth</span>
              {['Admin', 'app-user', 'auth-user'].map((r) => (
                <label key={r} className={styles.checkboxLabel}>
                  <input
                    type="checkbox"
                    className={styles.checkbox}
                    checked={allowedRoles.includes(r)}
                    onChange={() => handleRoleToggle(r)}
                  /> {r}
                </label>
              ))}
              <span className={styles.hint} style={{ marginTop: 6, marginBottom: 4 }}>rfe-glam</span>
              {['PanchayatAdmin', 'JobCreator', 'Labourer'].map((r) => (
                <label key={r} className={styles.checkboxLabel}>
                  <input
                    type="checkbox"
                    className={styles.checkbox}
                    checked={allowedRoles.includes(r)}
                    onChange={() => handleRoleToggle(r)}
                  /> {r}
                </label>
              ))}
            </div>
          </div>
          <div className={styles.field}>
            <label>Webhook URL <span className={styles.optional}>(optional)</span></label>
            <input 
              className={styles.input} 
              type="url" 
              placeholder="https://…" 
              value={webhookUrl}
              onChange={(e) => setWebhookUrl(e.target.value)}
            />
          </div>
          <div className={styles.modalActions}>
            <Button variant="secondary" type="button" onClick={() => setModalOpen(false)}>Cancel</Button>
            <Button type="submit" loading={registering}>Register App</Button>
          </div>
        </form>
      </Modal>

      {/* Product Keys Modal */}
      <LicenseModal
        open={selectedLicenseApp !== null}
        app={selectedLicenseApp}
        onClose={() => setSelectedLicenseApp(null)}
      />
    </div>
  )
}
