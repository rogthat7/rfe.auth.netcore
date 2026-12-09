using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;
using RFE.Auth.Core.Interfaces.Repositories;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Services
{
    public class LicenseRequestService : ILicenseRequestService
    {
        private const string TrackingCodePrefix = "rfe_req_";
        private const int DefaultMaxPendingPerEmail = 5;

        private readonly ILicenseRequestRepository _repository;
        private readonly ILicenseCryptoService _cryptoService;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<LicenseRequestService> _logger;

        public LicenseRequestService(
            ILicenseRequestRepository repository,
            ILicenseCryptoService cryptoService,
            IEmailSender emailSender = null,
            ILogger<LicenseRequestService> logger = null)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _cryptoService = cryptoService ?? throw new ArgumentNullException(nameof(cryptoService));
            _emailSender = emailSender;
            _logger = logger;
        }

        public async Task<LicenseServiceResult<SubmitLicenseRequestResponse>> SubmitRequestAsync(SubmitLicenseRequestDto request)
        {
            if (request == null)
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "Request payload is required.");
            }

            if (!string.IsNullOrWhiteSpace(request.CompanyWebsite))
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "Invalid request.");
            }

            if (string.IsNullOrWhiteSpace(request.AppId))
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "appId is required.");
            }

            var requesterName = string.IsNullOrWhiteSpace(request.RequesterName) ? null : request.RequesterName.Trim();
            if (string.IsNullOrEmpty(requesterName) || requesterName.Length < 2 || requesterName.Length > 150)
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "requesterName must be between 2 and 150 characters.");
            }

            var requesterEmail = string.IsNullOrWhiteSpace(request.RequesterEmail)
                ? null
                : request.RequesterEmail.Trim().ToLowerInvariant();
            if (!IsValidEmail(requesterEmail))
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "A valid requesterEmail is required.");
            }

            if (request.RequestedMaxInstances < 1 || request.RequestedMaxInstances > 50)
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "requestedMaxInstances must be between 1 and 50.");
            }

            var organization = string.IsNullOrWhiteSpace(request.Organization) ? null : request.Organization.Trim();
            if (organization != null && organization.Length > 200)
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "organization must not exceed 200 characters.");
            }

            var instanceId = string.IsNullOrWhiteSpace(request.InstanceId) ? null : request.InstanceId.Trim();
            if (instanceId != null && instanceId.Length > 128)
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "instanceId must not exceed 128 characters.");
            }

            var useCaseNotes = string.IsNullOrWhiteSpace(request.UseCaseNotes) ? null : request.UseCaseNotes.Trim();
            if (useCaseNotes != null && useCaseNotes.Length > 2000)
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "useCaseNotes must not exceed 2000 characters.");
            }

            string normalizedOrigin = null;
            if (!string.IsNullOrWhiteSpace(request.Origin))
            {
                var trimmedOrigin = request.Origin.Trim();
                if (!Uri.TryCreate(trimmedOrigin, UriKind.Absolute, out var uri) ||
                    (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                     !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) ||
                    string.IsNullOrEmpty(uri.Host))
                {
                    return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                        StatusCodes.Status400BadRequest,
                        "invalid_request",
                        "origin must be a valid http or https URL.");
                }

                normalizedOrigin = LicenseService.NormalizeOrigin(trimmedOrigin);
                if (normalizedOrigin.Length > 512)
                {
                    return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                        StatusCodes.Status400BadRequest,
                        "invalid_request",
                        "origin must not exceed 512 characters.");
                }
            }

            var app = await _repository.GetApplicationBySlugOrIdAsync(request.AppId.Trim());
            if (app == null)
            {
                return LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                    StatusCodes.Status404NotFound,
                    "application_not_found",
                    $"Application '{request.AppId.Trim()}' was not found.");
            }

            var trackingCode = GenerateTrackingCode();
            var trackingCodeHash = _cryptoService.HashProductKey(trackingCode);
            var now = DateTime.UtcNow;

            var entity = new AppLicenseRequest
            {
                RequestId = Guid.NewGuid(),
                AppId = app.AppId,
                RequesterName = requesterName,
                RequesterEmail = requesterEmail,
                Organization = organization,
                InstanceId = instanceId,
                Origin = normalizedOrigin,
                RequestedMaxInstances = request.RequestedMaxInstances,
                UseCaseNotes = useCaseNotes,
                TrackingCodeHash = trackingCodeHash,
                Status = "Pending",
                CreatedAt = now
            };

            var createResult = await _repository.CreateRequestAsync(entity, DefaultMaxPendingPerEmail);
            if (!createResult.Success)
            {
                return createResult.ErrorCode switch
                {
                    "duplicate_pending_request" => LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                        StatusCodes.Status409Conflict,
                        "duplicate_pending_request",
                        "A pending license request already exists for this application, email, and instance."),
                    "pending_request_limit_exceeded" => LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                        StatusCodes.Status429TooManyRequests,
                        "pending_request_limit_exceeded",
                        "Too many pending license requests exist for this email address."),
                    _ => LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(
                        StatusCodes.Status409Conflict,
                        createResult.ErrorCode ?? "request_failed",
                        "Unable to submit license request.")
                };
            }

            var saved = createResult.Request ?? entity;
            return LicenseServiceResult<SubmitLicenseRequestResponse>.Ok(
                new SubmitLicenseRequestResponse
                {
                    RequestId = saved.RequestId,
                    AppId = app.AppName,
                    Status = saved.Status,
                    TrackingCode = trackingCode,
                    CreatedAt = saved.CreatedAt
                },
                StatusCodes.Status201Created);
        }

        public async Task<LicenseServiceResult<LicenseRequestStatusDto>> GetStatusAsync(Guid requestId, string email, string trackingCode)
        {
            if (requestId == Guid.Empty ||
                (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(trackingCode)))
            {
                return LicenseServiceResult<LicenseRequestStatusDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "requestId and either email or trackingCode are required.");
            }

            var record = await _repository.GetRequestByIdAsync(requestId);
            if (record == null)
            {
                return LicenseServiceResult<LicenseRequestStatusDto>.Fail(
                    StatusCodes.Status404NotFound,
                    "request_not_found",
                    "License request not found.");
            }

            var emailAuthorized = false;
            if (!string.IsNullOrWhiteSpace(email))
            {
                var candidateEmail = email.Trim().ToLowerInvariant();
                var storedEmail = (record.RequesterEmail ?? string.Empty).Trim().ToLowerInvariant();
                emailAuthorized = ConstantTimeStringEquals(candidateEmail, storedEmail);
            }

            var trackingAuthorized = false;
            if (!string.IsNullOrWhiteSpace(trackingCode))
            {
                var candidateHash = _cryptoService.HashProductKey(trackingCode.Trim());
                trackingAuthorized = ConstantTimeStringEquals(candidateHash, record.TrackingCodeHash ?? string.Empty);
            }

            if (!emailAuthorized && !trackingAuthorized)
            {
                return LicenseServiceResult<LicenseRequestStatusDto>.Fail(
                    StatusCodes.Status404NotFound,
                    "request_not_found",
                    "License request not found.");
            }

            return LicenseServiceResult<LicenseRequestStatusDto>.Ok(new LicenseRequestStatusDto
            {
                RequestId = record.RequestId,
                AppId = record.AppName,
                Organization = record.Organization,
                RequestedMaxInstances = record.RequestedMaxInstances,
                Status = record.Status,
                CreatedAt = record.CreatedAt,
                ReviewedAt = record.ReviewedAt,
                ReviewNotes = record.ReviewNotes,
                IssuedKeyPrefix = record.IssuedKeyPrefix
            });
        }

        public async Task<LicenseServiceResult<IReadOnlyList<LicenseRequestSummaryDto>>> ListRequestsAsync(string status = null, string appId = null)
        {
            var records = await _repository.ListRequestsAsync(status, appId);
            var dtos = records.Select(r => new LicenseRequestSummaryDto
            {
                RequestId = r.RequestId,
                AppId = r.AppName,
                AppDisplayName = r.AppDisplayName ?? r.AppName,
                RequesterName = r.RequesterName,
                RequesterEmail = r.RequesterEmail,
                Organization = r.Organization,
                InstanceId = r.InstanceId,
                Origin = r.Origin,
                RequestedMaxInstances = r.RequestedMaxInstances,
                UseCaseNotes = r.UseCaseNotes,
                Status = r.Status,
                ReviewedByUserId = r.ReviewedByUserId,
                ReviewedAt = r.ReviewedAt,
                ReviewNotes = r.ReviewNotes,
                IssuedLicenseId = r.IssuedLicenseId,
                IssuedKeyPrefix = r.IssuedKeyPrefix,
                CreatedAt = r.CreatedAt
            }).ToList();

            return LicenseServiceResult<IReadOnlyList<LicenseRequestSummaryDto>>.Ok(dtos);
        }

        public async Task<LicenseServiceResult<ApproveLicenseRequestResponse>> ApproveRequestAsync(
            Guid requestId,
            ApproveLicenseRequestDto request,
            Guid? reviewedByUserId)
        {
            if (requestId == Guid.Empty)
            {
                return LicenseServiceResult<ApproveLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "requestId is required.");
            }

            if (request?.MaxInstances.HasValue == true && request.MaxInstances.Value < 1)
            {
                return LicenseServiceResult<ApproveLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "MaxInstances must be at least 1.");
            }

            if (request?.LeaseTtlSeconds.HasValue == true && request.LeaseTtlSeconds.Value <= 0)
            {
                return LicenseServiceResult<ApproveLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "LeaseTtlSeconds must be greater than 0.");
            }

            var reviewNotes = string.IsNullOrWhiteSpace(request?.ReviewNotes) ? null : request.ReviewNotes.Trim();
            if (reviewNotes != null && reviewNotes.Length > 1000)
            {
                return LicenseServiceResult<ApproveLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "ReviewNotes must not exceed 1000 characters.");
            }

            var labelOverride = string.IsNullOrWhiteSpace(request?.Label) ? null : request.Label.Trim();
            if (labelOverride != null && labelOverride.Length > 200)
            {
                return LicenseServiceResult<ApproveLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "Label must not exceed 200 characters.");
            }

            var utcNow = DateTime.UtcNow;
            string plaintextKey = null;
            List<string> effectiveOrigins = new List<string>();

            var repoResult = await _repository.ApproveRequestAsync(
                requestId,
                record =>
                {
                    plaintextKey = _cryptoService.GenerateProductKey();
                    var keyPrefix = _cryptoService.ExtractKeyPrefix(plaintextKey);
                    var keyHash = _cryptoService.HashProductKey(plaintextKey);

                    var maxInstances = request?.MaxInstances ?? Math.Max(1, record.RequestedMaxInstances);
                    var ownerName = string.IsNullOrWhiteSpace(record.Organization)
                        ? record.RequesterName
                        : record.Organization;
                    var defaultLabel = $"{ownerName} ({record.RequesterEmail})";
                    if (defaultLabel.Length > 200)
                    {
                        defaultLabel = defaultLabel.Substring(0, 200);
                    }

                    effectiveOrigins = request?.AllowedOrigins != null
                        ? LicenseService.NormalizeOrigins(request.AllowedOrigins)
                        : (!string.IsNullOrWhiteSpace(record.Origin)
                            ? LicenseService.NormalizeOrigins(new[] { record.Origin })
                            : new List<string>());

                    var allowedOriginsJson = effectiveOrigins.Count > 0
                        ? JsonConvert.SerializeObject(effectiveOrigins)
                        : null;

                    var metadataJson = request?.Metadata != null && request.Metadata.HasValues
                        ? request.Metadata.ToString(Formatting.None)
                        : null;

                    return new AppLicense
                    {
                        LicenseId = Guid.NewGuid(),
                        AppId = record.AppId,
                        KeyPrefix = keyPrefix,
                        KeyHash = keyHash,
                        Label = labelOverride ?? defaultLabel,
                        Status = "Active",
                        ExpiresAt = request?.ExpiresAt?.ToUniversalTime(),
                        MaxInstances = maxInstances,
                        LeaseTtlSeconds = request?.LeaseTtlSeconds,
                        AllowedOrigins = allowedOriginsJson,
                        MetadataJson = metadataJson,
                        CreatedAt = utcNow,
                        CreatedByUserId = reviewedByUserId
                    };
                },
                reviewedByUserId,
                reviewNotes,
                utcNow);

            if (!repoResult.Success)
            {
                return MapRepoReviewError<ApproveLicenseRequestResponse>(repoResult.ErrorCode);
            }

            var issued = repoResult.IssuedLicense;
            var appName = repoResult.AppName ?? repoResult.Request?.AppName;

            var emailSent = false;
            var shouldSendEmail = request?.SendEmail ?? true;
            if (shouldSendEmail && _emailSender != null && !string.IsNullOrWhiteSpace(repoResult.Request?.RequesterEmail))
            {
                try
                {
                    var subject = $"Your {appName} Product Key is Ready";
                    var body = BuildApprovalEmailBody(
                        appName,
                        repoResult.Request.RequesterName,
                        plaintextKey,
                        issued.MaxInstances,
                        effectiveOrigins,
                        requestId,
                        reviewNotes);
                    emailSent = await _emailSender.SendGeneralEmail(repoResult.Request.RequesterEmail, subject, body);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Best-effort approval email failed for license request {RequestId}", requestId);
                    emailSent = false;
                }
            }

            return LicenseServiceResult<ApproveLicenseRequestResponse>.Ok(new ApproveLicenseRequestResponse
            {
                RequestId = repoResult.Request.RequestId,
                Status = "Approved",
                ReviewedAt = repoResult.Request.ReviewedAt ?? utcNow,
                EmailSent = emailSent,
                License = new IssueLicenseResponse
                {
                    LicenseId = issued.LicenseId,
                    AppId = appName,
                    ProductKey = plaintextKey,
                    KeyPrefix = issued.KeyPrefix,
                    Label = issued.Label,
                    Status = issued.Status,
                    MaxInstances = issued.MaxInstances,
                    LeaseTtlSeconds = issued.LeaseTtlSeconds,
                    ExpiresAt = issued.ExpiresAt,
                    AllowedOrigins = effectiveOrigins,
                    Metadata = LicenseService.ParseJObject(issued.MetadataJson),
                    CreatedAt = issued.CreatedAt
                }
            });
        }

        public async Task<LicenseServiceResult<RejectLicenseRequestResponse>> RejectRequestAsync(
            Guid requestId,
            RejectLicenseRequestDto request,
            Guid? reviewedByUserId)
        {
            if (requestId == Guid.Empty)
            {
                return LicenseServiceResult<RejectLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "requestId is required.");
            }

            var reason = string.IsNullOrWhiteSpace(request?.Reason) ? null : request.Reason.Trim();
            if (reason != null && reason.Length > 1000)
            {
                return LicenseServiceResult<RejectLicenseRequestResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "Reason must not exceed 1000 characters.");
            }

            var utcNow = DateTime.UtcNow;
            var repoResult = await _repository.RejectRequestAsync(requestId, reviewedByUserId, reason, utcNow);
            if (!repoResult.Success)
            {
                return MapRepoReviewError<RejectLicenseRequestResponse>(repoResult.ErrorCode);
            }

            var appName = repoResult.AppName ?? repoResult.Request?.AppName;
            var emailSent = false;
            var shouldSendEmail = request?.SendEmail ?? true;
            if (shouldSendEmail && _emailSender != null && !string.IsNullOrWhiteSpace(repoResult.Request?.RequesterEmail))
            {
                try
                {
                    var subject = $"Update on your {appName} Product Key request";
                    var body = BuildRejectionEmailBody(appName, repoResult.Request.RequesterName, requestId, reason);
                    emailSent = await _emailSender.SendGeneralEmail(repoResult.Request.RequesterEmail, subject, body);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Best-effort rejection email failed for license request {RequestId}", requestId);
                    emailSent = false;
                }
            }

            return LicenseServiceResult<RejectLicenseRequestResponse>.Ok(new RejectLicenseRequestResponse
            {
                RequestId = repoResult.Request.RequestId,
                Status = "Rejected",
                ReviewedAt = repoResult.Request.ReviewedAt ?? utcNow,
                ReviewNotes = repoResult.Request.ReviewNotes,
                EmailSent = emailSent
            });
        }

        private static string GenerateTrackingCode()
        {
            var bytes = RandomNumberGenerator.GetBytes(16);
            return TrackingCodePrefix + Base64UrlEncoder.Encode(bytes);
        }

        private static bool IsValidEmail(string email)
        {
            if (string.IsNullOrWhiteSpace(email) || email.Length > 256 || email.Contains(' '))
            {
                return false;
            }

            if (!MailAddress.TryCreate(email, out var addr))
            {
                return false;
            }

            return string.Equals(addr.Address, email, StringComparison.OrdinalIgnoreCase) &&
                   !string.IsNullOrWhiteSpace(addr.Host) &&
                   addr.Host.Contains('.') &&
                   !addr.Host.StartsWith('.') &&
                   !addr.Host.EndsWith('.');
        }

        private static bool ConstantTimeStringEquals(string a, string b)
        {
            var hashA = SHA256.HashData(Encoding.UTF8.GetBytes(a ?? string.Empty));
            var hashB = SHA256.HashData(Encoding.UTF8.GetBytes(b ?? string.Empty));
            return CryptographicOperations.FixedTimeEquals(hashA, hashB);
        }

        private static LicenseServiceResult<T> MapRepoReviewError<T>(string errorCode)
        {
            return errorCode switch
            {
                "request_not_found" => LicenseServiceResult<T>.Fail(
                    StatusCodes.Status404NotFound,
                    "request_not_found",
                    "License request not found."),
                "request_already_reviewed" => LicenseServiceResult<T>.Fail(
                    StatusCodes.Status409Conflict,
                    "request_already_reviewed",
                    "This license request has already been reviewed."),
                _ => LicenseServiceResult<T>.Fail(
                    StatusCodes.Status409Conflict,
                    errorCode ?? "request_review_failed",
                    "Unable to review license request.")
            };
        }

        private static string BuildApprovalEmailBody(
            string appName,
            string requesterName,
            string productKey,
            int maxInstances,
            IReadOnlyList<string> allowedOrigins,
            Guid requestId,
            string reviewNotes)
        {
            var originsText = allowedOrigins != null && allowedOrigins.Count > 0
                ? string.Join(", ", allowedOrigins.Select(WebUtility.HtmlEncode))
                : "Any origin";

            var notesHtml = !string.IsNullOrWhiteSpace(reviewNotes)
                ? $"<p><strong>Notes:</strong> {WebUtility.HtmlEncode(reviewNotes)}</p>"
                : string.Empty;

            return $@"
<div style=""font-family: system-ui, -apple-system, sans-serif; line-height: 1.5; color: #0f172a;"">
  <h2>Your {WebUtility.HtmlEncode(appName)} Product Key is Ready</h2>
  <p>Hello {WebUtility.HtmlEncode(requesterName)},</p>
  <p>Your license request (<code>{requestId}</code>) has been approved.</p>
  <p><strong>Product Key:</strong><br/>
     <code style=""display:inline-block;padding:8px 12px;background:#f1f5f9;border-radius:6px;font-size:14px;"">{WebUtility.HtmlEncode(productKey)}</code>
  </p>
  <p><strong>Max Instances:</strong> {maxInstances}<br/>
     <strong>Allowed Origins:</strong> {originsText}</p>
  {notesHtml}
  <p>Please store this key securely. For security reasons, it cannot be retrieved again after issuance.</p>
</div>";
        }

        private static string BuildRejectionEmailBody(
            string appName,
            string requesterName,
            Guid requestId,
            string reason)
        {
            var reasonHtml = !string.IsNullOrWhiteSpace(reason)
                ? $"<p><strong>Reason:</strong> {WebUtility.HtmlEncode(reason)}</p>"
                : string.Empty;

            return $@"
<div style=""font-family: system-ui, -apple-system, sans-serif; line-height: 1.5; color: #0f172a;"">
  <h2>Update on Your {WebUtility.HtmlEncode(appName)} Product Key Request</h2>
  <p>Hello {WebUtility.HtmlEncode(requesterName)},</p>
  <p>Your license request (<code>{requestId}</code>) could not be approved at this time.</p>
  {reasonHtml}
</div>";
        }
    }
}
