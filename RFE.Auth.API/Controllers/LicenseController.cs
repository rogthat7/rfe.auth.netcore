using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.API.Controllers
{
    /// <summary>
    /// Product Key &amp; Signed License Lease management and verification endpoints for backend-backed RFE client apps (including RfeAuthEnabled = false deployments).
    /// </summary>
    [ApiController]
    [Route("api/licenses")]
    public class LicenseController : ControllerBase
    {
        private readonly ILicenseService _licenseService;

        public LicenseController(ILicenseService licenseService)
        {
            _licenseService = licenseService ?? throw new ArgumentNullException(nameof(licenseService));
        }

        /// <summary>
        /// Issues a new Product Key for a registered application (AdminOnly). The plaintext key is returned once in the response.
        /// </summary>
        [HttpPost]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> IssueLicense([FromBody] IssueLicenseRequest request)
        {
            var result = await _licenseService.IssueLicenseAsync(request, ExtractUserId());
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return StatusCode(StatusCodes.Status201Created, new
            {
                success = true,
                data = result.Data
            });
        }

        /// <summary>
        /// Lists masked product keys (no hashes or plaintext keys), optionally filtered by appId or status (AdminOnly).
        /// </summary>
        [HttpGet]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> ListLicenses([FromQuery] string appId = null, [FromQuery] string status = null)
        {
            var result = await _licenseService.ListLicensesAsync(appId, status);
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return Ok(new
            {
                success = true,
                data = result.Data
            });
        }

        /// <summary>
        /// Gets detailed license metadata and all instance activation seats for a license (AdminOnly).
        /// </summary>
        [HttpGet("{licenseId:guid}")]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetLicenseById(Guid licenseId)
        {
            var result = await _licenseService.GetLicenseByIdAsync(licenseId);
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return Ok(new
            {
                success = true,
                data = result.Data
            });
        }

        /// <summary>
        /// Updates mutable license settings such as label, maxInstances, leaseTtlSeconds, expiresAt, allowedOrigins, metadata, or status (AdminOnly).
        /// </summary>
        [HttpPatch("{licenseId:guid}")]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> UpdateLicense(Guid licenseId, [FromBody] UpdateLicenseRequest request)
        {
            var result = await _licenseService.UpdateLicenseAsync(licenseId, request);
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return Ok(new
            {
                success = true,
                data = result.Data
            });
        }

        /// <summary>
        /// Revokes a product key immediately so client backends purge cached leases on next refresh (AdminOnly).
        /// </summary>
        [HttpPost("{licenseId:guid}/revoke")]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> RevokeLicense(Guid licenseId, [FromBody] RevokeLicenseRequest request = null)
        {
            var result = await _licenseService.RevokeLicenseAsync(licenseId, request);
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return Ok(new
            {
                success = true,
                message = result.Message
            });
        }

        /// <summary>
        /// Force-deactivates an active instance seat to free capacity under maxInstances (AdminOnly).
        /// </summary>
        [HttpDelete("{licenseId:guid}/activations/{activationId:guid}")]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> ForceDeactivateActivation(Guid licenseId, Guid activationId)
        {
            var result = await _licenseService.ForceDeactivateActivationAsync(licenseId, activationId);
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return Ok(new
            {
                success = true,
                message = result.Message
            });
        }

        /// <summary>
        /// Verifies a client backend Product Key, binds/refreshes its stable instanceId seat, and mints an ES256 signed rfe-license+jwt lease.
        /// </summary>
        /// <remarks>
        /// Returns machine-readable error codes on 401/403 (invalid_key, license_revoked, license_suspended, license_expired, origin_not_allowed, instance_limit_exceeded).
        /// Client backends should purge cached leases on 401/403 and use the offline grace window only on transient 5xx/network failures.
        /// </remarks>
        [HttpPost("verify")]
        [AllowAnonymous]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> Verify([FromBody] VerifyLicenseRequest request)
        {
            var clientIp = HttpContext?.Connection?.RemoteIpAddress?.ToString();
            var result = await _licenseService.VerifyLicenseAsync(request, clientIp);
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return Ok(new
            {
                success = true,
                data = result.Data
            });
        }

        /// <summary>
        /// Gracefully releases an instance activation seat using the productKey, appId, and instanceId.
        /// </summary>
        [HttpPost("deactivate")]
        [AllowAnonymous]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Deactivate([FromBody] DeactivateLicenseRequest request)
        {
            var result = await _licenseService.DeactivateByKeyAsync(request);
            if (!result.Success)
            {
                return ErrorResult(result);
            }

            return Ok(new
            {
                success = true,
                message = result.Message
            });
        }

        /// <summary>
        /// Publishes the ECDSA P-256 (ES256) public JWKS used by client backends to verify rfe-license+jwt leases offline.
        /// </summary>
        [HttpGet("/.well-known/license-jwks.json")]
        [HttpGet("jwks.json")]
        [AllowAnonymous]
        [ProducesResponseType(StatusCodes.Status200OK)]
        public IActionResult GetJwks()
        {
            if (Response != null)
            {
                Response.Headers["Cache-Control"] = "public, max-age=3600";
            }

            return Content(_licenseService.GetJwksJson(), "application/json");
        }

        private IActionResult ErrorResult<T>(LicenseServiceResult<T> result)
        {
            return StatusCode(result.StatusCode, new
            {
                success = false,
                error = result.ErrorCode,
                message = result.Message
            });
        }

        private Guid? ExtractUserId()
        {
            var raw = User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                   ?? User?.FindFirst("sub")?.Value
                   ?? User?.FindFirst("userId")?.Value;
            return Guid.TryParse(raw, out var userId) ? userId : (Guid?)null;
        }
    }
}
