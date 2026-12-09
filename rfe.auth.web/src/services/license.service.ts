/* ─── License Service ─────────────────────────────────────────────────────── */
import { api } from './api'
import type { ApiResponse } from '../types/api.types'
import type {
  ApproveLicenseRequestPayload,
  ApproveLicenseRequestResponse,
  IssueLicenseRequest,
  IssueLicenseResponse,
  LicenseDetail,
  LicenseRequestStatusResponse,
  LicenseRequestSummary,
  LicenseSummary,
  RejectLicenseRequestPayload,
  RejectLicenseRequestResponse,
  RevokeLicenseRequest,
  SubmitLicenseRequestPayload,
  SubmitLicenseRequestResponse,
  UpdateLicenseRequest,
} from '../types/license.types'

export const licenseService = {
  async listLicenses(appId?: string, status?: string): Promise<LicenseSummary[]> {
    const res = await api.get<ApiResponse<LicenseSummary[]>>('/api/licenses', {
      params: {
        ...(appId ? { appId } : {}),
        ...(status ? { status } : {}),
      },
    })
    return res.data.data
  },

  async getLicenseById(licenseId: string): Promise<LicenseDetail> {
    const res = await api.get<ApiResponse<LicenseDetail>>(`/api/licenses/${licenseId}`)
    return res.data.data
  },

  async issueLicense(req: IssueLicenseRequest): Promise<IssueLicenseResponse> {
    const res = await api.post<ApiResponse<IssueLicenseResponse>>('/api/licenses', req)
    return res.data.data
  },

  async updateLicense(licenseId: string, req: UpdateLicenseRequest): Promise<LicenseSummary> {
    const res = await api.patch<ApiResponse<LicenseSummary>>(`/api/licenses/${licenseId}`, req)
    return res.data.data
  },

  async revokeLicense(licenseId: string, req: RevokeLicenseRequest = {}): Promise<void> {
    await api.post(`/api/licenses/${licenseId}/revoke`, req)
  },

  async deactivateInstance(licenseId: string, activationId: string): Promise<void> {
    await api.delete(`/api/licenses/${licenseId}/activations/${activationId}`)
  },

  async submitLicenseRequest(
    payload: SubmitLicenseRequestPayload
  ): Promise<SubmitLicenseRequestResponse> {
    const res = await api.post<ApiResponse<SubmitLicenseRequestResponse>>(
      '/api/licenses/requests',
      payload
    )
    return res.data.data
  },

  async getLicenseRequestStatus(params: {
    requestId: string
    email?: string
    trackingCode?: string
  }): Promise<LicenseRequestStatusResponse> {
    const res = await api.get<ApiResponse<LicenseRequestStatusResponse>>(
      '/api/licenses/requests/status',
      {
        params: {
          requestId: params.requestId,
          ...(params.email ? { email: params.email } : {}),
          ...(params.trackingCode ? { trackingCode: params.trackingCode } : {}),
        },
      }
    )
    return res.data.data
  },

  async listLicenseRequests(
    status?: string,
    appId?: string
  ): Promise<LicenseRequestSummary[]> {
    const res = await api.get<ApiResponse<LicenseRequestSummary[]>>(
      '/api/licenses/requests',
      {
        params: {
          ...(status ? { status } : {}),
          ...(appId ? { appId } : {}),
        },
      }
    )
    return res.data.data
  },

  async approveLicenseRequest(
    requestId: string,
    payload: ApproveLicenseRequestPayload = {}
  ): Promise<ApproveLicenseRequestResponse> {
    const res = await api.post<ApiResponse<ApproveLicenseRequestResponse>>(
      `/api/licenses/requests/${requestId}/approve`,
      payload
    )
    return res.data.data
  },

  async rejectLicenseRequest(
    requestId: string,
    payload: RejectLicenseRequestPayload = {}
  ): Promise<RejectLicenseRequestResponse> {
    const res = await api.post<ApiResponse<RejectLicenseRequestResponse>>(
      `/api/licenses/requests/${requestId}/reject`,
      payload
    )
    return res.data.data
  },
}
