/* ─── License Service ─────────────────────────────────────────────────────── */
import { api } from './api'
import type { ApiResponse } from '../types/api.types'
import type {
  IssueLicenseRequest,
  IssueLicenseResponse,
  LicenseDetail,
  LicenseSummary,
  RevokeLicenseRequest,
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
}
