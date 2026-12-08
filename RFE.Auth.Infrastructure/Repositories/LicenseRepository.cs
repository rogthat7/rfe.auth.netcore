using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using RFE.Auth.Core.Interfaces.Repositories;
using RFE.Auth.Core.Interfaces.Shared;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.License;
using RFE.Auth.Infrastructure.Repositories.Shared;

namespace RFE.Auth.Infrastructure.Repositories
{
    public class LicenseRepository : RepositoryBase, ILicenseRepository
    {
        public LicenseRepository(IUnitOfWork unitOfWork) : base(unitOfWork)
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

        public async Task<AppLicense> CreateLicenseAsync(AppLicense license)
        {
            if (license == null) throw new ArgumentNullException(nameof(license));
            if (license.LicenseId == Guid.Empty)
            {
                license.LicenseId = Guid.NewGuid();
            }
            if (license.CreatedAt == default)
            {
                license.CreatedAt = DateTime.UtcNow;
            }

            const string sql = @"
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

            var conn = EnsureOpenConnection();
            await conn.ExecuteAsync(sql, license);
            return license;
        }

        public async Task<IReadOnlyList<LicenseSummaryRecord>> ListLicensesAsync(string appId = null, string status = null)
        {
            var normalizedAppId = string.IsNullOrWhiteSpace(appId) ? null : appId.Trim();
            var normalizedStatus = string.IsNullOrWhiteSpace(status) ? null : status.Trim();

            const string sql = @"
                SELECT
                    l.""LicenseId"",
                    l.""AppId"",
                    a.""AppName"",
                    l.""KeyPrefix"",
                    l.""Label"",
                    l.""Status"",
                    l.""ExpiresAt"",
                    l.""MaxInstances"",
                    COALESCE(act.""ActiveInstances"", 0) AS ""ActiveInstances"",
                    l.""LeaseTtlSeconds"",
                    l.""AllowedOrigins"",
                    l.""MetadataJson"",
                    l.""CreatedAt"",
                    l.""CreatedByUserId"",
                    l.""RevokedAt"",
                    l.""RevocationReason"",
                    l.""LastVerifiedAt""
                FROM ""AUTH"".""AppLicenses"" l
                INNER JOIN ""AUTH"".""Application"" a ON l.""AppId"" = a.""AppId""
                LEFT JOIN (
                    SELECT ""LicenseId"", COUNT(*)::int AS ""ActiveInstances""
                    FROM ""AUTH"".""AppLicenseActivations""
                    WHERE ""Status"" = 'Active'
                    GROUP BY ""LicenseId""
                ) act ON l.""LicenseId"" = act.""LicenseId""
                WHERE (@AppId IS NULL OR LOWER(a.""AppName"") = LOWER(@AppId) OR CAST(a.""AppId"" AS text) = LOWER(@AppId))
                  AND (@Status IS NULL OR LOWER(l.""Status"") = LOWER(@Status))
                ORDER BY l.""CreatedAt"" DESC;";

            var conn = EnsureOpenConnection();
            var rows = await conn.QueryAsync<LicenseSummaryRecord>(sql, new
            {
                AppId = normalizedAppId,
                Status = normalizedStatus
            });
            return rows.ToList();
        }

        public async Task<LicenseDetailRecord> GetLicenseByIdAsync(Guid licenseId)
        {
            const string licenseSql = @"
                SELECT
                    l.""LicenseId"",
                    l.""AppId"",
                    a.""AppName"",
                    l.""KeyPrefix"",
                    l.""Label"",
                    l.""Status"",
                    l.""ExpiresAt"",
                    l.""MaxInstances"",
                    0 AS ""ActiveInstances"",
                    l.""LeaseTtlSeconds"",
                    l.""AllowedOrigins"",
                    l.""MetadataJson"",
                    l.""CreatedAt"",
                    l.""CreatedByUserId"",
                    l.""RevokedAt"",
                    l.""RevocationReason"",
                    l.""LastVerifiedAt""
                FROM ""AUTH"".""AppLicenses"" l
                INNER JOIN ""AUTH"".""Application"" a ON l.""AppId"" = a.""AppId""
                WHERE l.""LicenseId"" = @LicenseId
                LIMIT 1;";

            const string activationsSql = @"
                SELECT
                    ""ActivationId"", ""LicenseId"", ""InstanceId"", ""Origin"", ""AppVersion"",
                    ""Status"", ""FirstActivatedAt"", ""LastSeenAt"", ""LeaseExpiresAt"", ""ClientIp""
                FROM ""AUTH"".""AppLicenseActivations""
                WHERE ""LicenseId"" = @LicenseId
                ORDER BY ""LastSeenAt"" DESC;";

            var conn = EnsureOpenConnection();
            var detail = await conn.QueryFirstOrDefaultAsync<LicenseDetailRecord>(licenseSql, new { LicenseId = licenseId });
            if (detail == null)
            {
                return null;
            }

            var activations = (await conn.QueryAsync<AppLicenseActivation>(activationsSql, new { LicenseId = licenseId })).ToList();
            detail.Activations = activations;
            detail.ActiveInstances = activations.Count(a => string.Equals(a.Status, "Active", StringComparison.OrdinalIgnoreCase));
            return detail;
        }

        public async Task<AppLicense> UpdateLicenseAsync(Guid licenseId, LicenseUpdateFields update)
        {
            if (update == null) throw new ArgumentNullException(nameof(update));

            const string selectSql = @"
                SELECT
                    ""LicenseId"", ""AppId"", ""KeyPrefix"", ""KeyHash"", ""Label"", ""Status"",
                    ""ExpiresAt"", ""MaxInstances"", ""LeaseTtlSeconds"", ""AllowedOrigins"", ""MetadataJson"",
                    ""CreatedAt"", ""CreatedByUserId"", ""RevokedAt"", ""RevocationReason"", ""LastVerifiedAt""
                FROM ""AUTH"".""AppLicenses""
                WHERE ""LicenseId"" = @LicenseId
                LIMIT 1;";

            const string updateSql = @"
                UPDATE ""AUTH"".""AppLicenses""
                SET ""Label"" = @Label,
                    ""ExpiresAt"" = @ExpiresAt,
                    ""MaxInstances"" = @MaxInstances,
                    ""LeaseTtlSeconds"" = @LeaseTtlSeconds,
                    ""AllowedOrigins"" = @AllowedOrigins,
                    ""MetadataJson"" = @MetadataJson,
                    ""Status"" = @Status
                WHERE ""LicenseId"" = @LicenseId;";

            var conn = EnsureOpenConnection();
            var license = await conn.QueryFirstOrDefaultAsync<AppLicense>(selectSql, new { LicenseId = licenseId });
            if (license == null)
            {
                return null;
            }

            if (update.UpdateLabel) license.Label = update.Label;
            if (update.UpdateExpiresAt) license.ExpiresAt = update.ExpiresAt;
            if (update.MaxInstances.HasValue) license.MaxInstances = update.MaxInstances.Value;
            if (update.UpdateLeaseTtlSeconds) license.LeaseTtlSeconds = update.LeaseTtlSeconds;
            if (update.UpdateAllowedOrigins) license.AllowedOrigins = update.AllowedOrigins;
            if (update.UpdateMetadataJson) license.MetadataJson = update.MetadataJson;
            if (!string.IsNullOrWhiteSpace(update.Status)) license.Status = update.Status.Trim();

            await conn.ExecuteAsync(updateSql, license);
            return license;
        }

        public async Task<bool> RevokeLicenseAsync(Guid licenseId, string status, string reason, DateTime revokedAt)
        {
            const string sql = @"
                UPDATE ""AUTH"".""AppLicenses""
                SET ""Status"" = @Status,
                    ""RevocationReason"" = @Reason,
                    ""RevokedAt"" = @RevokedAt
                WHERE ""LicenseId"" = @LicenseId;";

            var conn = EnsureOpenConnection();
            var affected = await conn.ExecuteAsync(sql, new
            {
                LicenseId = licenseId,
                Status = string.IsNullOrWhiteSpace(status) ? "Revoked" : status.Trim(),
                Reason = reason,
                RevokedAt = revokedAt.ToUniversalTime()
            });
            return affected > 0;
        }

        public async Task<bool> ForceDeactivateActivationAsync(Guid licenseId, Guid activationId)
        {
            const string sql = @"
                UPDATE ""AUTH"".""AppLicenseActivations""
                SET ""Status"" = 'Deactivated'
                WHERE ""LicenseId"" = @LicenseId
                  AND ""ActivationId"" = @ActivationId;";

            var conn = EnsureOpenConnection();
            var affected = await conn.ExecuteAsync(sql, new
            {
                LicenseId = licenseId,
                ActivationId = activationId
            });
            return affected > 0;
        }

        public async Task<VerifyActivationResult> VerifyAndUpsertActivationAsync(
            string keyHash,
            string expectedAppName,
            string instanceId,
            string origin,
            string appVersion,
            string clientIp,
            Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)> validatePolicy,
            DateTime utcNow)
        {
            const string lockLicenseSql = @"
                SELECT
                    l.""LicenseId"", l.""AppId"", l.""KeyPrefix"", l.""KeyHash"", l.""Label"", l.""Status"",
                    l.""ExpiresAt"", l.""MaxInstances"", l.""LeaseTtlSeconds"", l.""AllowedOrigins"", l.""MetadataJson"",
                    l.""CreatedAt"", l.""CreatedByUserId"", l.""RevokedAt"", l.""RevocationReason"", l.""LastVerifiedAt"",
                    a.""AppName""
                FROM ""AUTH"".""AppLicenses"" l
                INNER JOIN ""AUTH"".""Application"" a ON l.""AppId"" = a.""AppId""
                WHERE l.""KeyHash"" = @KeyHash
                FOR UPDATE OF l;";

            const string selectActivationSql = @"
                SELECT
                    ""ActivationId"", ""LicenseId"", ""InstanceId"", ""Origin"", ""AppVersion"",
                    ""Status"", ""FirstActivatedAt"", ""LastSeenAt"", ""LeaseExpiresAt"", ""ClientIp""
                FROM ""AUTH"".""AppLicenseActivations""
                WHERE ""LicenseId"" = @LicenseId
                  AND ""InstanceId"" = @InstanceId
                LIMIT 1;";

            const string countActiveSql = @"
                SELECT COUNT(*)::int
                FROM ""AUTH"".""AppLicenseActivations""
                WHERE ""LicenseId"" = @LicenseId
                  AND ""Status"" = 'Active';";

            const string updateActivationSql = @"
                UPDATE ""AUTH"".""AppLicenseActivations""
                SET ""Status"" = 'Active',
                    ""Origin"" = @Origin,
                    ""AppVersion"" = @AppVersion,
                    ""ClientIp"" = @ClientIp,
                    ""LastSeenAt"" = @LastSeenAt
                WHERE ""ActivationId"" = @ActivationId;";

            const string insertActivationSql = @"
                INSERT INTO ""AUTH"".""AppLicenseActivations"" (
                    ""ActivationId"", ""LicenseId"", ""InstanceId"", ""Origin"", ""AppVersion"",
                    ""Status"", ""FirstActivatedAt"", ""LastSeenAt"", ""LeaseExpiresAt"", ""ClientIp""
                )
                VALUES (
                    @ActivationId, @LicenseId, @InstanceId, @Origin, @AppVersion,
                    @Status, @FirstActivatedAt, @LastSeenAt, @LeaseExpiresAt, @ClientIp
                );";

            const string touchLicenseSql = @"
                UPDATE ""AUTH"".""AppLicenses""
                SET ""LastVerifiedAt"" = @LastVerifiedAt
                WHERE ""LicenseId"" = @LicenseId;";

            var now = utcNow.ToUniversalTime();
            var conn = EnsureOpenConnection();

            using var tx = conn.BeginTransaction();
            try
            {
                var row = await conn.QueryFirstOrDefaultAsync<LockedLicenseRow>(
                    lockLicenseSql,
                    new { KeyHash = keyHash },
                    transaction: tx);

                if (row == null || !string.Equals(row.AppName, expectedAppName, StringComparison.OrdinalIgnoreCase))
                {
                    tx.Rollback();
                    return new VerifyActivationResult
                    {
                        Success = false,
                        ErrorCode = "invalid_key"
                    };
                }

                if (validatePolicy != null)
                {
                    var (allowed, errorCode) = validatePolicy(row, origin, now);
                    if (!allowed)
                    {
                        tx.Rollback();
                        return new VerifyActivationResult
                        {
                            Success = false,
                            ErrorCode = errorCode,
                            License = row,
                            AppName = row.AppName
                        };
                    }
                }

                var existing = await conn.QueryFirstOrDefaultAsync<AppLicenseActivation>(
                    selectActivationSql,
                    new { LicenseId = row.LicenseId, InstanceId = instanceId },
                    transaction: tx);

                AppLicenseActivation activation;
                if (existing != null && string.Equals(existing.Status, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    existing.Origin = origin;
                    existing.AppVersion = appVersion;
                    existing.ClientIp = clientIp;
                    existing.LastSeenAt = now;

                    await conn.ExecuteAsync(updateActivationSql, existing, transaction: tx);
                    activation = existing;
                }
                else
                {
                    var activeCount = await conn.ExecuteScalarAsync<int>(
                        countActiveSql,
                        new { LicenseId = row.LicenseId },
                        transaction: tx);

                    if (activeCount >= row.MaxInstances)
                    {
                        tx.Rollback();
                        return new VerifyActivationResult
                        {
                            Success = false,
                            ErrorCode = "instance_limit_exceeded",
                            License = row,
                            AppName = row.AppName,
                            ActiveInstances = activeCount
                        };
                    }

                    if (existing != null)
                    {
                        existing.Status = "Active";
                        existing.Origin = origin;
                        existing.AppVersion = appVersion;
                        existing.ClientIp = clientIp;
                        existing.LastSeenAt = now;

                        await conn.ExecuteAsync(updateActivationSql, existing, transaction: tx);
                        activation = existing;
                    }
                    else
                    {
                        activation = new AppLicenseActivation
                        {
                            ActivationId = Guid.NewGuid(),
                            LicenseId = row.LicenseId,
                            InstanceId = instanceId,
                            Origin = origin,
                            AppVersion = appVersion,
                            Status = "Active",
                            FirstActivatedAt = now,
                            LastSeenAt = now,
                            ClientIp = clientIp
                        };

                        await conn.ExecuteAsync(insertActivationSql, activation, transaction: tx);
                    }
                }

                row.LastVerifiedAt = now;
                await conn.ExecuteAsync(
                    touchLicenseSql,
                    new { LicenseId = row.LicenseId, LastVerifiedAt = now },
                    transaction: tx);

                var finalActiveCount = await conn.ExecuteScalarAsync<int>(
                    countActiveSql,
                    new { LicenseId = row.LicenseId },
                    transaction: tx);

                tx.Commit();

                return new VerifyActivationResult
                {
                    Success = true,
                    License = row,
                    AppName = row.AppName,
                    Activation = activation,
                    ActiveInstances = finalActiveCount
                };
            }
            catch
            {
                try
                {
                    tx.Rollback();
                }
                catch
                {
                    // Ignore rollback errors after failed transaction
                }
                throw;
            }
        }

        public async Task<bool> DeactivateByKeyAsync(string keyHash, string expectedAppName, string instanceId, DateTime utcNow)
        {
            const string sql = @"
                UPDATE ""AUTH"".""AppLicenseActivations"" act
                SET ""Status"" = 'Deactivated',
                    ""LastSeenAt"" = @UtcNow
                FROM ""AUTH"".""AppLicenses"" l
                INNER JOIN ""AUTH"".""Application"" a ON l.""AppId"" = a.""AppId""
                WHERE act.""LicenseId"" = l.""LicenseId""
                  AND l.""KeyHash"" = @KeyHash
                  AND LOWER(a.""AppName"") = LOWER(@ExpectedAppName)
                  AND act.""InstanceId"" = @InstanceId;";

            var conn = EnsureOpenConnection();
            var affected = await conn.ExecuteAsync(sql, new
            {
                KeyHash = keyHash,
                ExpectedAppName = expectedAppName,
                InstanceId = instanceId,
                UtcNow = utcNow.ToUniversalTime()
            });
            return affected > 0;
        }

        public async Task UpdateActivationLeaseExpiryAsync(Guid activationId, DateTime leaseExpiresAt)
        {
            const string sql = @"
                UPDATE ""AUTH"".""AppLicenseActivations""
                SET ""LeaseExpiresAt"" = @LeaseExpiresAt
                WHERE ""ActivationId"" = @ActivationId;";

            var conn = EnsureOpenConnection();
            await conn.ExecuteAsync(sql, new
            {
                ActivationId = activationId,
                LeaseExpiresAt = leaseExpiresAt.ToUniversalTime()
            });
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

        private sealed class LockedLicenseRow : AppLicense
        {
            public string AppName { get; set; }
        }
    }
}
