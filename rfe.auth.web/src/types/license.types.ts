/* ─── License Types ───────────────────────────────────────────────────────── */

export type LicenseStatus = 'Active' | 'Suspended' | 'Revoked'

export type ActivationStatus = 'Active' | 'Deactivated'

export interface LicenseActivation {
  activationId: string
  licenseId: string
  instanceId: string
  origin?: string | null
  appVersion?: string | null
  status: ActivationStatus | string
  firstActivatedAt: string
  lastSeenAt: string
  leaseExpiresAt?: string | null
  clientIp?: string | null
}

export interface LicenseSummary {
  licenseId: string
  appId: string
  keyPrefix: string
  label?: string | null
  status: LicenseStatus
  expiresAt?: string | null
  maxInstances: number
  activeInstances: number
  leaseTtlSeconds?: number | null
  allowedOrigins: string[]
  metadata?: Record<string, unknown> | null
  createdAt: string
  revokedAt?: string | null
  revocationReason?: string | null
  lastVerifiedAt?: string | null
}

export interface LicenseDetail extends LicenseSummary {
  activations: LicenseActivation[]
}

export interface IssueLicenseRequest {
  appId: string
  label?: string
  expiresAt?: string
  maxInstances?: number
  leaseTtlSeconds?: number
  allowedOrigins?: string[]
  metadata?: Record<string, unknown>
}

export interface IssueLicenseResponse {
  licenseId: string
  appId: string
  productKey: string
  keyPrefix: string
  label?: string | null
  status: LicenseStatus
  maxInstances: number
  leaseTtlSeconds?: number | null
  expiresAt?: string | null
  allowedOrigins: string[]
  metadata?: Record<string, unknown> | null
  createdAt: string
}

export interface UpdateLicenseRequest {
  label?: string
  expiresAt?: string | null
  clearExpiresAt?: boolean
  maxInstances?: number
  leaseTtlSeconds?: number | null
  clearLeaseTtl?: boolean
  allowedOrigins?: string[]
  metadata?: Record<string, unknown>
  status?: 'Active' | 'Suspended'
}

export interface RevokeLicenseRequest {
  reason?: string
  status?: 'Revoked' | 'Suspended'
}
