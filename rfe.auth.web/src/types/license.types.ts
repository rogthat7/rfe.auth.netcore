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

export type LicenseRequestStatus = 'Pending' | 'Approved' | 'Rejected'

export interface SubmitLicenseRequestPayload {
  appId: string
  requesterName: string
  requesterEmail: string
  organization?: string
  instanceId?: string
  origin?: string
  requestedMaxInstances?: number
  useCaseNotes?: string
  companyWebsite?: string
}

export interface SubmitLicenseRequestResponse {
  requestId: string
  appId: string
  status: LicenseRequestStatus | string
  trackingCode: string
  createdAt: string
}

export interface LicenseRequestStatusResponse {
  requestId: string
  appId: string
  organization?: string | null
  requestedMaxInstances: number
  status: LicenseRequestStatus | string
  createdAt: string
  reviewedAt?: string | null
  reviewNotes?: string | null
  issuedKeyPrefix?: string | null
}

export interface LicenseRequestSummary {
  requestId: string
  appId: string
  appDisplayName?: string | null
  requesterName: string
  requesterEmail: string
  organization?: string | null
  instanceId?: string | null
  origin?: string | null
  requestedMaxInstances: number
  useCaseNotes?: string | null
  status: LicenseRequestStatus | string
  reviewedByUserId?: string | null
  reviewedAt?: string | null
  reviewNotes?: string | null
  issuedLicenseId?: string | null
  issuedKeyPrefix?: string | null
  createdAt: string
}

export interface ApproveLicenseRequestPayload {
  label?: string
  maxInstances?: number
  expiresAt?: string
  leaseTtlSeconds?: number
  allowedOrigins?: string[]
  metadata?: Record<string, unknown>
  reviewNotes?: string
  sendEmail?: boolean
}

export interface ApproveLicenseRequestResponse {
  requestId: string
  status: LicenseRequestStatus | string
  reviewedAt: string
  emailSent: boolean
  license: IssueLicenseResponse
}

export interface RejectLicenseRequestPayload {
  reason?: string
  sendEmail?: boolean
}

export interface RejectLicenseRequestResponse {
  requestId: string
  status: LicenseRequestStatus | string
  reviewedAt: string
  reviewNotes?: string | null
  emailSent: boolean
}
