using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.API.Controllers
{
    /// <summary>
    /// Self-service Product Key request submission, status tracking, and admin approval/rejection endpoints.
    /// </summary>
    [ApiController]
    [Route("api/licenses/requests")]
    public class LicenseRequestController : ControllerBase
    {
        private readonly ILicenseRequestService _licenseRequestService;

        public LicenseRequestController(ILicenseRequestService licenseRequestService)
        {
            _licenseRequestService = licenseRequestService ?? throw new ArgumentNullException(nameof(licenseRequestService));
        }

        /// <summary>
        /// Submits a public self-service Product Key request for admin approval. Returns a one-time trackingCode.
        /// </summary>
        [HttpPost]
        [AllowAnonymous]
        [EnableRateLimiting("LicenseRequestSubmit")]
        [ProducesResponseType(StatusCodes.Status201Created)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
        public async Task<IActionResult> SubmitRequest([FromBody] SubmitLicenseRequestDto request)
        {
            var result = await _licenseRequestService.SubmitRequestAsync(request);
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
        /// Checks the status of a license request by requestId plus either requester email or one-time trackingCode.
        /// </summary>
        [HttpGet("status")]
        [AllowAnonymous]
        [EnableRateLimiting("LicenseRequestStatus")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
        public async Task<IActionResult> CheckStatus(
            [FromQuery] Guid requestId,
            [FromQuery] string email = null,
            [FromQuery] string trackingCode = null)
        {
            var result = await _licenseRequestService.GetStatusAsync(requestId, email, trackingCode);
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
        /// Lists license requests ordered with Pending requests first (AdminOnly).
        /// </summary>
        [HttpGet]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> ListRequests([FromQuery] string status = null, [FromQuery] string appId = null)
        {
            var result = await _licenseRequestService.ListRequestsAsync(status, appId);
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
        /// Atomically approves a pending license request, issues a new Product Key, and optionally emails the requester (AdminOnly).
        /// </summary>
        [HttpPost("{requestId:guid}/approve")]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> ApproveRequest(Guid requestId, [FromBody] ApproveLicenseRequestDto request = null)
        {
            var result = await _licenseRequestService.ApproveRequestAsync(requestId, request, ExtractUserId());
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
        /// Atomically rejects a pending license request and optionally emails the requester (AdminOnly).
        /// </summary>
        [HttpPost("{requestId:guid}/reject")]
        [Authorize(Policy = "AdminOnly")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> RejectRequest(Guid requestId, [FromBody] RejectLicenseRequestDto request = null)
        {
            var result = await _licenseRequestService.RejectRequestAsync(requestId, request, ExtractUserId());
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
