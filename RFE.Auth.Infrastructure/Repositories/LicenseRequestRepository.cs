using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Npgsql;
using RFE.Auth.Core.Interfaces.Repositories;
using RFE.Auth.Core.Interfaces.Shared;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.License;
using RFE.Auth.Infrastructure.Repositories.Shared;

namespace RFE.Auth.Infrastructure.Repositories
{
    public class LicenseRequestRepository : RepositoryBase, ILicenseRequestRepository
    {
        public LicenseRequestRepository(IUnitOfWork unitOfWork) : base(unitOfWork)
        {
        }

        public async Task<Application> GetApplicationBySlugOrIdAsync(string appIdOrSlug)
        {
            if (string.IsNullOrWhiteSpace(appIdOrSlug))
            {
                return null;
            }

            var trimmed = appIdOrSlug.Trim();
            Guid? parsedAppId = Guid.TryParse(trimmed, out var guid) ? guid : null;

            const string sql = @"
                SELECT ""AppId"", ""AppName"", ""DisplayName"", ""Description"", ""WebhookUrl"", ""CreatedAt""
                FROM ""AUTH"".""Application""
                WHERE LOWER(""AppName"") = LOWER(@AppSlug)
                   OR (@AppGuid IS NOT NULL AND ""AppId"" = @AppGuid)
                LIMIT 1;";

            var conn = EnsureOpenConnection();
            return await conn.QueryFirstOrDefaultAsync<Application>(sql, new
            {
                AppSlug = trimmed,
                AppGuid = parsedAppId
            });
        }

        public async Task<CreateLicenseRequestResult> CreateRequestAsync(AppLicenseRequest request, int maxPendingPerEmail = 5)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            if (request.RequestId == Guid.Empty)
            {
                request.RequestId = Guid.NewGuid();
            }

            if (request.CreatedAt == default)
            {
                request.CreatedAt = DateTime.UtcNow;
            }

            const string duplicateCheckSql = @"
                SELECT ""RequestId""
                FROM ""AUTH"".""AppLicenseRequests""
                WHERE ""AppId"" = @AppId
                  AND LOWER(""RequesterEmail"") = LOWER(@RequesterEmail)
                  AND COALESCE(""InstanceId"", '') = COALESCE(@InstanceId, '')
                  AND ""Status"" = 'Pending'
                LIMIT 1;";

            const string pendingCountSql = @"
                SELECT COUNT(*)::int
                FROM ""AUTH"".""AppLicenseRequests""
                WHERE ""AppId"" = @AppId
                  AND LOWER(""RequesterEmail"") = LOWER(@RequesterEmail)
                  AND ""Status"" = 'Pending';";

            const string insertSql = @"
                INSERT INTO ""AUTH"".""AppLicenseRequests"" (
                    ""RequestId"", ""AppId"", ""RequesterName"", ""RequesterEmail"", ""Organization"",
                    ""InstanceId"", ""Origin"", ""RequestedMaxInstances"", ""UseCaseNotes"", ""TrackingCodeHash"",
                    ""Status"", ""ReviewedByUserId"", ""ReviewedAt"", ""ReviewNotes"", ""IssuedLicenseId"", ""CreatedAt""
                )
                VALUES (
                    @RequestId, @AppId, @RequesterName, @RequesterEmail, @Organization,
                    @InstanceId, @Origin, @RequestedMaxInstances, @UseCaseNotes, @TrackingCodeHash,
                    @Status, @ReviewedByUserId, @ReviewedAt, @ReviewNotes, @IssuedLicenseId, @CreatedAt
                );";

            var conn = EnsureOpenConnection();
            using var tx = conn.BeginTransaction();
            try
            {
                var existingPendingId = await conn.QueryFirstOrDefaultAsync<Guid?>(
                    duplicateCheckSql,
                    new
                    {
                        request.AppId,
                        request.RequesterEmail,
                        request.InstanceId
                    },
                    transaction: tx);

                if (existingPendingId.HasValue)
                {
                    tx.Rollback();
                    return new CreateLicenseRequestResult
                    {
                        Success = false,
                        ErrorCode = "duplicate_pending_request"
                    };
                }

                var pendingCount = await conn.ExecuteScalarAsync<int>(
                    pendingCountSql,
                    new
                    {
                        request.AppId,
                        request.RequesterEmail
                    },
                    transaction: tx);

                if (pendingCount >= maxPendingPerEmail)
                {
                    tx.Rollback();
                    return new CreateLicenseRequestResult
                    {
                        Success = false,
                        ErrorCode = "pending_request_limit_exceeded"
                    };
                }

                await conn.ExecuteAsync(insertSql, request, transaction: tx);
                tx.Commit();

                return new CreateLicenseRequestResult
                {
                    Success = true,
                    Request = request
                };
            }
            catch (PostgresException ex) when (ex.SqlState == "23505")
            {
                SafeRollback(tx);
                return new CreateLicenseRequestResult
                {
                    Success = false,
                    ErrorCode = "duplicate_pending_request"
                };
            }
            catch
            {
                SafeRollback(tx);
                throw;
            }
        }

        public async Task<LicenseRequestRecord> GetRequestByIdAsync(Guid requestId)
        {
            const string sql = @"
                SELECT
                    r.""RequestId"",
                    r.""AppId"",
                    a.""AppName"",
                    a.""DisplayName"" AS ""AppDisplayName"",
                    r.""RequesterName"",
                    r.""RequesterEmail"",
                    r.""Organization"",
                    r.""InstanceId"",
                    r.""Origin"",
                    r.""RequestedMaxInstances"",
                    r.""UseCaseNotes"",
                    r.""TrackingCodeHash"",
                    r.""Status"",
                    r.""ReviewedByUserId"",
                    r.""ReviewedAt"",
                    r.""ReviewNotes"",
                    r.""IssuedLicenseId"",
                    l.""KeyPrefix"" AS ""IssuedKeyPrefix"",
                    r.""CreatedAt""
                FROM ""AUTH"".""AppLicenseRequests"" r
                INNER JOIN ""AUTH"".""Application"" a ON r.""AppId"" = a.""AppId""
                LEFT JOIN ""AUTH"".""AppLicenses"" l ON r.""IssuedLicenseId"" = l.""LicenseId""
                WHERE r.""RequestId"" = @RequestId
                LIMIT 1;";

            var conn = EnsureOpenConnection();
            return await conn.QueryFirstOrDefaultAsync<LicenseRequestRecord>(sql, new { RequestId = requestId });
        }

        public async Task<IReadOnlyList<LicenseRequestRecord>> ListRequestsAsync(string status = null, string appId = null)
        {
            var normalizedStatus = string.IsNullOrWhiteSpace(status) ? null : status.Trim();
            var normalizedAppId = string.IsNullOrWhiteSpace(appId) ? null : appId.Trim();

            const string sql = @"
                SELECT
                    r.""RequestId"",
                    r.""AppId"",
                    a.""AppName"",
                    a.""DisplayName"" AS ""AppDisplayName"",
                    r.""RequesterName"",
                    r.""RequesterEmail"",
                    r.""Organization"",
                    r.""InstanceId"",
                    r.""Origin"",
                    r.""RequestedMaxInstances"",
                    r.""UseCaseNotes"",
                    r.""TrackingCodeHash"",
                    r.""Status"",
                    r.""ReviewedByUserId"",
                    r.""ReviewedAt"",
                    r.""ReviewNotes"",
                    r.""IssuedLicenseId"",
                    l.""KeyPrefix"" AS ""IssuedKeyPrefix"",
                    r.""CreatedAt""
                FROM ""AUTH"".""AppLicenseRequests"" r
                INNER JOIN ""AUTH"".""Application"" a ON r.""AppId"" = a.""AppId""
                LEFT JOIN ""AUTH"".""AppLicenses"" l ON r.""IssuedLicenseId"" = l.""LicenseId""
                WHERE (@Status IS NULL OR LOWER(r.""Status"") = LOWER(@Status))
                  AND (@AppId IS NULL OR LOWER(a.""AppName"") = LOWER(@AppId) OR CAST(a.""AppId"" AS text) = LOWER(@AppId))
                ORDER BY CASE WHEN r.""Status"" = 'Pending' THEN 0 ELSE 1 END, r.""CreatedAt"" DESC;";

            var conn = EnsureOpenConnection();
            var rows = await conn.QueryAsync<LicenseRequestRecord>(sql, new
            {
                Status = normalizedStatus,
                AppId = normalizedAppId
            });
            return rows.ToList();
        }

        public async Task<ApproveLicenseRequestRepoResult> ApproveRequestAsync(
            Guid requestId,
            Func<LicenseRequestRecord, AppLicense> buildLicense,
            Guid? reviewedByUserId,
            string reviewNotes,
            DateTime utcNow)
        {
            if (buildLicense == null) throw new ArgumentNullException(nameof(buildLicense));

            const string lockRequestSql = @"
                SELECT
                    r.""RequestId"",
                    r.""AppId"",
                    a.""AppName"",
                    a.""DisplayName"" AS ""AppDisplayName"",
                    r.""RequesterName"",
                    r.""RequesterEmail"",
                    r.""Organization"",
                    r.""InstanceId"",
                    r.""Origin"",
                    r.""RequestedMaxInstances"",
                    r.""UseCaseNotes"",
                    r.""TrackingCodeHash"",
                    r.""Status"",
                    r.""ReviewedByUserId"",
                    r.""ReviewedAt"",
                    r.""ReviewNotes"",
                    r.""IssuedLicenseId"",
                    NULL AS ""IssuedKeyPrefix"",
                    r.""CreatedAt""
                FROM ""AUTH"".""AppLicenseRequests"" r
                INNER JOIN ""AUTH"".""Application"" a ON r.""AppId"" = a.""AppId""
                WHERE r.""RequestId"" = @RequestId
                FOR UPDATE OF r;";

            const string insertLicenseSql = @"
                INSERT INTO ""AUTH"".""AppLicenses"" (
                    ""LicenseId"", ""AppId"", ""KeyPrefix"", ""KeyHash"", ""Label"", ""Status"",
                    ""ExpiresAt"", ""MaxInstances"", ""LeaseTtlSeconds"", ""AllowedOrigins"", ""MetadataJson"",
                    ""CreatedAt"", ""CreatedByUserId"", ""RevokedAt"", ""RevocationReason"", ""LastVerifiedAt""
                )
                VALUES (
                    @LicenseId, @AppId, @KeyPrefix, @KeyHash, @Label, @Status,
                    @ExpiresAt, @MaxInstances, @LeaseTtlSeconds, @AllowedOrigins, @MetadataJson,
                    @CreatedAt, @CreatedByUserId, @RevokedAt, @RevocationReason, @LastVerifiedAt
                );";

            const string updateRequestSql = @"
                UPDATE ""AUTH"".""AppLicenseRequests""
                SET ""Status"" = 'Approved',
                    ""ReviewedByUserId"" = @ReviewedByUserId,
                    ""ReviewedAt"" = @UtcNow,
                    ""ReviewNotes"" = @ReviewNotes,
                    ""IssuedLicenseId"" = @IssuedLicenseId
                WHERE ""RequestId"" = @RequestId;";

            var now = utcNow.ToUniversalTime();
            var conn = EnsureOpenConnection();
            using var tx = conn.BeginTransaction();
            try
            {
                var row = await conn.QueryFirstOrDefaultAsync<LicenseRequestRecord>(
                    lockRequestSql,
                    new { RequestId = requestId },
                    transaction: tx);

                if (row == null)
                {
                    tx.Rollback();
                    return new ApproveLicenseRequestRepoResult
                    {
                        Success = false,
                        ErrorCode = "request_not_found"
                    };
                }

                if (!string.Equals(row.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                {
                    tx.Rollback();
                    return new ApproveLicenseRequestRepoResult
                    {
                        Success = false,
                        ErrorCode = "request_already_reviewed",
                        Request = row,
                        AppName = row.AppName
                    };
                }

                var license = buildLicense(row);
                if (license.LicenseId == Guid.Empty)
                {
                    license.LicenseId = Guid.NewGuid();
                }
                if (license.CreatedAt == default)
                {
                    license.CreatedAt = now;
                }

                await conn.ExecuteAsync(insertLicenseSql, license, transaction: tx);
                await conn.ExecuteAsync(updateRequestSql, new
                {
                    RequestId = requestId,
                    ReviewedByUserId = reviewedByUserId,
                    UtcNow = now,
                    ReviewNotes = reviewNotes,
                    IssuedLicenseId = license.LicenseId
                }, transaction: tx);

                tx.Commit();

                row.Status = "Approved";
                row.ReviewedByUserId = reviewedByUserId;
                row.ReviewedAt = now;
                row.ReviewNotes = reviewNotes;
                row.IssuedLicenseId = license.LicenseId;
                row.IssuedKeyPrefix = license.KeyPrefix;

                return new ApproveLicenseRequestRepoResult
                {
                    Success = true,
                    Request = row,
                    IssuedLicense = license,
                    AppName = row.AppName
                };
            }
            catch
            {
                SafeRollback(tx);
                throw;
            }
        }

        public async Task<RejectLicenseRequestRepoResult> RejectRequestAsync(
            Guid requestId,
            Guid? reviewedByUserId,
            string reviewNotes,
            DateTime utcNow)
        {
            const string lockRequestSql = @"
                SELECT
                    r.""RequestId"",
                    r.""AppId"",
                    a.""AppName"",
                    a.""DisplayName"" AS ""AppDisplayName"",
                    r.""RequesterName"",
                    r.""RequesterEmail"",
                    r.""Organization"",
                    r.""InstanceId"",
                    r.""Origin"",
                    r.""RequestedMaxInstances"",
                    r.""UseCaseNotes"",
                    r.""TrackingCodeHash"",
                    r.""Status"",
                    r.""ReviewedByUserId"",
                    r.""ReviewedAt"",
                    r.""ReviewNotes"",
                    r.""IssuedLicenseId"",
                    NULL AS ""IssuedKeyPrefix"",
                    r.""CreatedAt""
                FROM ""AUTH"".""AppLicenseRequests"" r
                INNER JOIN ""AUTH"".""Application"" a ON r.""AppId"" = a.""AppId""
                WHERE r.""RequestId"" = @RequestId
                FOR UPDATE OF r;";

            const string updateRequestSql = @"
                UPDATE ""AUTH"".""AppLicenseRequests""
                SET ""Status"" = 'Rejected',
                    ""ReviewedByUserId"" = @ReviewedByUserId,
                    ""ReviewedAt"" = @UtcNow,
                    ""ReviewNotes"" = @ReviewNotes
                WHERE ""RequestId"" = @RequestId;";

            var now = utcNow.ToUniversalTime();
            var conn = EnsureOpenConnection();
            using var tx = conn.BeginTransaction();
            try
            {
                var row = await conn.QueryFirstOrDefaultAsync<LicenseRequestRecord>(
                    lockRequestSql,
                    new { RequestId = requestId },
                    transaction: tx);

                if (row == null)
                {
                    tx.Rollback();
                    return new RejectLicenseRequestRepoResult
                    {
                        Success = false,
                        ErrorCode = "request_not_found"
                    };
                }

                if (!string.Equals(row.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                {
                    tx.Rollback();
                    return new RejectLicenseRequestRepoResult
                    {
                        Success = false,
                        ErrorCode = "request_already_reviewed",
                        Request = row,
                        AppName = row.AppName
                    };
                }

                await conn.ExecuteAsync(updateRequestSql, new
                {
                    RequestId = requestId,
                    ReviewedByUserId = reviewedByUserId,
                    UtcNow = now,
                    ReviewNotes = reviewNotes
                }, transaction: tx);

                tx.Commit();

                row.Status = "Rejected";
                row.ReviewedByUserId = reviewedByUserId;
                row.ReviewedAt = now;
                row.ReviewNotes = reviewNotes;

                return new RejectLicenseRequestRepoResult
                {
                    Success = true,
                    Request = row,
                    AppName = row.AppName
                };
            }
            catch
            {
                SafeRollback(tx);
                throw;
            }
        }

        private IDbConnection EnsureOpenConnection()
        {
            var conn = _unitOfWork.DbConnection;
            if (conn.State == ConnectionState.Broken)
            {
                conn.Close();
            }

            if (conn.State != ConnectionState.Open)
            {
                conn.Open();
            }

            return conn;
        }

        private static void SafeRollback(IDbTransaction tx)
        {
            try
            {
                tx.Rollback();
            }
            catch
            {
                // Ignore rollback errors after failed transaction
            }
        }
    }
}
