/* ─── AuthLayout — 40/60 Split ────────────────────────────────────────────── */
import type { ReactNode } from 'react'
import { Shield } from 'lucide-react'
import styles from './AuthLayout.module.css'

interface AuthStat {
  value: string
  label: string
}

interface AuthLayoutProps {
  children: ReactNode
  title?: string
  tagline?: string
  subtitle?: string
  stats?: AuthStat[]
  maxWidth?: number
}

const STATS: AuthStat[] = [
  { value: '12K+',  label: 'Registered Users' },
  { value: '450+',  label: 'Panchayats Connected' },
  { value: '98%',   label: 'API Uptime' },
]

export function AuthLayout({
  children,
  tagline = 'Connecting Communities, Creating Opportunities',
  subtitle = 'Auth API',
  stats = STATS,
  maxWidth,
}: AuthLayoutProps) {
  return (
    <div className={styles.root}>
      {/* ── Left Panel 40% ── */}
      <div className={styles.left}>
        <div className={styles.leftInner}>
          {/* Brand */}
          <div className={styles.brand}>
            <div className={styles.brandIcon}><Shield size={28} strokeWidth={2.5} /></div>
            <div>
              <div className={styles.brandName}>RFE Auth</div>
              <div className={styles.brandSub}>{subtitle}</div>
            </div>
          </div>

          {/* Tagline */}
          <p className={styles.tagline}>{tagline}</p>

          {/* Stat Cards */}
          <div className={styles.stats}>
            {stats.map((s, i) => (
              <div key={i} className={styles.statCard}>
                <span className={styles.statValue}>{s.value}</span>
                <span className={styles.statLabel}>{s.label}</span>
              </div>
            ))}
          </div>
        </div>

        {/* Background grid pattern */}
        <div className={styles.grid} aria-hidden />
      </div>

      {/* ── Right Panel 60% ── */}
      <div className={styles.right}>
        <div
          className={styles.formContainer}
          style={maxWidth ? { maxWidth: `${maxWidth}px` } : undefined}
        >
          {children}
        </div>
      </div>
    </div>
  )
}
