using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cryptography.KeyDerivation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenIddict.Abstractions;
using RFE.Auth.API.Helpers;
using RFE.Auth.API.Models.User;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.Role;
using RFE.Auth.Core.Models.User;

namespace RFE.Auth.API.Models
{
    public static class PrepDB
    {
        private const int MaxMigrationAttempts = 3;

        public static void PrepPopulation(IApplicationBuilder app, IWebHostEnvironment env = null, IConfiguration configuration = null)
        {
            var resolvedEnv = env ?? app.ApplicationServices.GetService<IWebHostEnvironment>();
            var resolvedConfig = configuration ?? app.ApplicationServices.GetService<IConfiguration>();
            var logger = app.ApplicationServices.GetService<ILoggerFactory>()?.CreateLogger("RFE.Auth.API.Models.PrepDB");

            for (var attempt = 1; attempt <= MaxMigrationAttempts; attempt++)
            {
                try
                {
                    using var serviceScope = app.ApplicationServices.CreateScope();
                    var sp = serviceScope.ServiceProvider;
                    var dbContext = sp.GetService<DatabaseContext>();
                    if (dbContext == null)
                    {
                        logger?.LogWarning("DatabaseContext is not registered; skipping database migration and seeding.");
                        return;
                    }

                    var scopedEnv = resolvedEnv ?? sp.GetService<IWebHostEnvironment>();
                    var scopedConfig = resolvedConfig ?? sp.GetService<IConfiguration>();

                    SeedData(dbContext, scopedEnv, scopedConfig, logger);
                    SeedOpenIddictClientsAsync(sp, scopedConfig, logger).GetAwaiter().GetResult();
                    return;
                }
                catch (Exception ex) when (attempt < MaxMigrationAttempts && IsTransientDatabaseException(ex))
                {
                    var delay = TimeSpan.FromSeconds(2 * attempt);
                    logger?.LogWarning(ex,
                        "Database migration/seeding attempt {Attempt}/{MaxAttempts} failed due to a transient error. Retrying in {DelaySeconds}s...",
                        attempt, MaxMigrationAttempts, delay.TotalSeconds);
                    Console.WriteLine($"[PrepDB] Attempt {attempt}/{MaxMigrationAttempts} failed: {ex.Message}. Retrying in {delay.TotalSeconds}s...");
                    Thread.Sleep(delay);
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Database migration/seeding failed on attempt {Attempt}/{MaxAttempts}.", attempt, MaxMigrationAttempts);
                    Console.Error.WriteLine($"[PrepDB] Fatal error on attempt {attempt}/{MaxMigrationAttempts}: {ex}");
                    throw;
                }
            }
        }

        public static bool IsTransientDatabaseException(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                if (current is PostgresException pgEx)
                {
                    return pgEx.IsTransient;
                }

                if (current is NpgsqlException or TimeoutException or SocketException or EndOfStreamException)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool ShouldSeedDemoUsers(IWebHostEnvironment env, IConfiguration configuration)
        {
            if (env != null)
            {
                if (env.IsDevelopment())
                {
                    return true;
                }
            }
            else if (string.Equals(configuration?["ASPNETCORE_ENVIRONMENT"], Environments.Development, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return string.Equals(configuration?["SeedDemoUsers"], "true", StringComparison.OrdinalIgnoreCase);
        }

        public static IReadOnlyList<Uri> BuildClientRedirectUris(IConfiguration configuration, IEnumerable<string> baseUris)
        {
            var uris = new List<Uri>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddUri(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return;
                }

                if (Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed) && seen.Add(parsed.AbsoluteUri))
                {
                    uris.Add(parsed);
                }
            }

            if (baseUris != null)
            {
                foreach (var baseUri in baseUris)
                {
                    AddUri(baseUri);
                }
            }

            var clientAppUrl = configuration?["ClientAppUrl"];
            if (!string.IsNullOrWhiteSpace(clientAppUrl))
            {
                var trimmed = clientAppUrl.Trim().TrimEnd('/');
                AddUri($"{trimmed}/oauth-callback");
                AddUri($"{trimmed}/signin-oidc");
                AddUri($"{trimmed}/callback");
                AddUri(trimmed);
            }

            var extraFromArray = configuration?.GetSection("OpenIddict:RedirectUris").Get<string[]>() ?? Array.Empty<string>();
            foreach (var raw in extraFromArray)
            {
                AddUri(raw);
            }

            var extraFromString = configuration?["OpenIddict:RedirectUris"];
            if (!string.IsNullOrWhiteSpace(extraFromString))
            {
                foreach (var raw in extraFromString.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    AddUri(raw);
                }
            }

            return uris;
        }

        public static IReadOnlyList<Uri> BuildClientPostLogoutRedirectUris(IConfiguration configuration, IEnumerable<string> baseUris)
        {
            var uris = new List<Uri>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddUri(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return;
                }

                if (Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed) && seen.Add(parsed.AbsoluteUri))
                {
                    uris.Add(parsed);
                }
            }

            if (baseUris != null)
            {
                foreach (var baseUri in baseUris)
                {
                    AddUri(baseUri);
                }
            }

            var clientAppUrl = configuration?["ClientAppUrl"];
            if (!string.IsNullOrWhiteSpace(clientAppUrl))
            {
                var trimmed = clientAppUrl.Trim().TrimEnd('/');
                AddUri($"{trimmed}/oauth-callback");
                AddUri($"{trimmed}/signin-oidc");
                AddUri($"{trimmed}/callback");
                AddUri(trimmed);
            }

            var extraFromArray = configuration?.GetSection("OpenIddict:PostLogoutRedirectUris").Get<string[]>() ?? Array.Empty<string>();
            foreach (var raw in extraFromArray)
            {
                AddUri(raw);
            }

            var extraFromString = configuration?["OpenIddict:PostLogoutRedirectUris"];
            if (!string.IsNullOrWhiteSpace(extraFromString))
            {
                foreach (var raw in extraFromString.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    AddUri(raw);
                }
            }

            return uris;
        }

        private static void SeedData(DatabaseContext databaseContext, IWebHostEnvironment env, IConfiguration configuration, ILogger logger)
        {
            logger?.LogInformation("Applying database migrations...");
            Console.WriteLine("Applying Migrations");
            databaseContext.Database.Migrate();

            logger?.LogInformation("Seeding baseline roles, applications, permissions, and admin user...");
            Console.WriteLine("Adding Data - Seeding...");

            // 1. Ensure Roles
            var roleAppUser = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "appUser") ?? new Roles { RoleName = "appUser" };
            var roleAuthUser = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "authUser") ?? new Roles { RoleName = "authUser" };
            var roleLaborer = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "Laborer") ?? new Roles { RoleName = "Laborer" };
            var roleEmployer = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "Employer") ?? new Roles { RoleName = "Employer" };
            var rolePanchayat = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "PanchayatAdmin") ?? new Roles { RoleName = "PanchayatAdmin" };
            var roleAdmin = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "Admin") ?? new Roles { RoleName = "Admin" };
            var roleLabourer = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "Labourer") ?? new Roles { RoleName = "Labourer" };
            var roleJobCreator = databaseContext.Roles.FirstOrDefault(r => r.RoleName == "JobCreator") ?? new Roles { RoleName = "JobCreator" };

            if (roleAppUser.RoleId == Guid.Empty) databaseContext.Roles.Add(roleAppUser);
            if (roleAuthUser.RoleId == Guid.Empty) databaseContext.Roles.Add(roleAuthUser);
            if (roleLaborer.RoleId == Guid.Empty) databaseContext.Roles.Add(roleLaborer);
            if (roleEmployer.RoleId == Guid.Empty) databaseContext.Roles.Add(roleEmployer);
            if (rolePanchayat.RoleId == Guid.Empty) databaseContext.Roles.Add(rolePanchayat);
            if (roleAdmin.RoleId == Guid.Empty) databaseContext.Roles.Add(roleAdmin);
            if (roleLabourer.RoleId == Guid.Empty) databaseContext.Roles.Add(roleLabourer);
            if (roleJobCreator.RoleId == Guid.Empty) databaseContext.Roles.Add(roleJobCreator);
            databaseContext.SaveChanges();

            // 2. Ensure Applications
            var appFish = databaseContext.Apps.FirstOrDefault(a => a.AppName == "fish-tracker") ?? new Application { AppName = "fish-tracker", DisplayName = "Fish Tracker" };
            var appAuth = databaseContext.Apps.FirstOrDefault(a => a.AppName == "rfe-auth") ?? new Application { AppName = "rfe-auth", DisplayName = "RFE Auth" };
            var appGlam = databaseContext.Apps.FirstOrDefault(a => a.AppName == "rfe-glam-app") ?? new Application { AppName = "rfe-glam-app", DisplayName = "RFE Glam App" };
            if (appFish.AppId == Guid.Empty) databaseContext.Apps.Add(appFish);
            if (appAuth.AppId == Guid.Empty) databaseContext.Apps.Add(appAuth);
            if (appGlam.AppId == Guid.Empty) databaseContext.Apps.Add(appGlam);
            databaseContext.SaveChanges();

            // 3. Ensure System Admin AuthUser (safe in all environments)
            var adminPassword = configuration?["SeedAdminPassword"] ?? "rogthat7";
            var userSystemAdmin = databaseContext.AuthUsers.FirstOrDefault(u => u.Username == "admin");
            if (userSystemAdmin == null)
            {
                userSystemAdmin = new AuthUser
                {
                    Email = "admin@rfeauth.com",
                    Username = "admin",
                    Password = EncryptionHelper.EncodePasswordToBase64(adminPassword),
                    Phone = 9999900000,
                    IsVerified = true
                };
                databaseContext.AuthUsers.Add(userSystemAdmin);
                databaseContext.SaveChanges();
            }

            // 4. Ensure AppPermission
            var permBase = databaseContext.AppPermissions.FirstOrDefault(p => p.PermissionName == "modbase") ?? new AppPermission
            {
                PermissionName = "modbase",
                PermissionType = "BASIC"
            };
            if (permBase.PermissionId == Guid.Empty) databaseContext.AppPermissions.Add(permBase);
            databaseContext.SaveChanges();

            // Ensure admin role & permission mappings
            if (userSystemAdmin.UserId != null &&
                !databaseContext.UserRoles.Any(ur => ur.UserId == userSystemAdmin.UserId.Value && ur.RoleId == roleAdmin.RoleId && ur.AppId == appAuth.AppId))
            {
                databaseContext.UserRoles.Add(new UserRole { UserId = userSystemAdmin.UserId.Value, RoleId = roleAdmin.RoleId, AppId = appAuth.AppId });
            }
            if (userSystemAdmin.UserId != null &&
                !databaseContext.UserAppPermissions.Any(uap => uap.UserId == userSystemAdmin.UserId.Value && uap.AppId == appAuth.AppId && uap.PermissionId == permBase.PermissionId))
            {
                databaseContext.UserAppPermissions.Add(new UserAppPermission { UserId = userSystemAdmin.UserId.Value, AppId = appAuth.AppId, PermissionId = permBase.PermissionId });
            }
            databaseContext.SaveChanges();

            // 5. Seed dev/demo users only in Development or when SeedDemoUsers=true
            if (!ShouldSeedDemoUsers(env, configuration))
            {
                logger?.LogInformation("Skipping demo user seeding outside Development environment.");
                return;
            }

            var userFishAdmin = databaseContext.AuthUsers.FirstOrDefault(u => u.Phone == 8806329362) ?? new AuthUser
            {
                Email = "admin@fish-tracker.com",
                Username = "admin@fish-tracker.com",
                Password = EncryptionHelper.EncodePasswordToBase64("admin"),
                Phone = 8806329362,
                IsVerified = true
            };
            var userEmployer = databaseContext.AuthUsers.FirstOrDefault(u => u.Phone == 9876543210) ?? new AuthUser
            {
                Email = "employer@auth.com",
                Username = "9876543210",
                Password = EncryptionHelper.EncodePasswordToBase64("hashed"),
                Phone = 9876543210,
                IsVerified = true
            };
            var userLaborer = databaseContext.AuthUsers.FirstOrDefault(u => u.Phone == 9876543211) ?? new AuthUser
            {
                Email = "laborer@auth.com",
                Username = "9876543211",
                Password = EncryptionHelper.EncodePasswordToBase64("hashed"),
                Phone = 9876543211,
                IsVerified = true
            };
            var userPanchayat = databaseContext.AuthUsers.FirstOrDefault(u => u.Phone == 9876543212) ?? new AuthUser
            {
                Email = "panchayat@auth.com",
                Username = "9876543212",
                Password = EncryptionHelper.EncodePasswordToBase64("hashed"),
                Phone = 9876543212,
                IsVerified = true
            };
            var userAdmin = databaseContext.AuthUsers.FirstOrDefault(u => u.Phone == 9876543213) ?? new AuthUser
            {
                Email = "admin@auth.com",
                Username = "9876543213",
                Password = EncryptionHelper.EncodePasswordToBase64("hashed"),
                Phone = 9876543213,
                IsVerified = true
            };

            userFishAdmin.IsVerified = true;
            userEmployer.IsVerified = true;
            userLaborer.IsVerified = true;
            userPanchayat.IsVerified = true;
            userAdmin.IsVerified = true;

            if (userFishAdmin.UserId == null) databaseContext.AuthUsers.Add(userFishAdmin);
            if (userEmployer.UserId == null) databaseContext.AuthUsers.Add(userEmployer);
            if (userLaborer.UserId == null) databaseContext.AuthUsers.Add(userLaborer);
            if (userPanchayat.UserId == null) databaseContext.AuthUsers.Add(userPanchayat);
            if (userAdmin.UserId == null) databaseContext.AuthUsers.Add(userAdmin);
            databaseContext.SaveChanges();

            // Ensure Demo UserRoles
            var mappings = new[]
            {
                (userFishAdmin.UserId, roleAppUser.RoleId, appFish.AppId),
                (userEmployer.UserId, roleJobCreator.RoleId, appGlam.AppId),
                (userLaborer.UserId, roleLabourer.RoleId, appGlam.AppId),
                (userPanchayat.UserId, rolePanchayat.RoleId, appGlam.AppId),
                (userAdmin.UserId, roleAdmin.RoleId, appAuth.AppId),
            };

            foreach (var (uId, rId, aId) in mappings)
            {
                if (uId != null && !databaseContext.UserRoles.Any(ur => ur.UserId == uId.Value && ur.RoleId == rId && ur.AppId == aId))
                {
                    databaseContext.UserRoles.Add(new UserRole { UserId = uId.Value, RoleId = rId, AppId = aId });
                }
            }
            databaseContext.SaveChanges();

            // Ensure Demo UserAppPermissions
            var appPerms = new[]
            {
                (userFishAdmin.UserId, appFish.AppId),
                (userEmployer.UserId, appGlam.AppId),
                (userLaborer.UserId, appGlam.AppId),
                (userPanchayat.UserId, appGlam.AppId),
                (userAdmin.UserId, appAuth.AppId),
            };

            foreach (var (uId, aId) in appPerms)
            {
                if (uId != null && !databaseContext.UserAppPermissions.Any(uap => uap.UserId == uId.Value && uap.AppId == aId && uap.PermissionId == permBase.PermissionId))
                {
                    databaseContext.UserAppPermissions.Add(new UserAppPermission { UserId = uId.Value, AppId = aId, PermissionId = permBase.PermissionId });
                }
            }
            databaseContext.SaveChanges();
        }

        private static string HashPassword(string password)
        {
            // generate a 128-bit salt using a cryptographically strong random sequence of nonzero values
            byte[] salt = new byte[128 / 8];
            RandomNumberGenerator.Fill(salt);
            Console.WriteLine($"Salt: {Convert.ToBase64String(salt)}");

            // derive a 256-bit subkey (use HMACSHA256 with 100,000 iterations)
            string hashed = Convert.ToBase64String(KeyDerivation.Pbkdf2(
                password: password,
                salt: salt,
                prf: KeyDerivationPrf.HMACSHA256,
                iterationCount: 100000,
                numBytesRequested: 256 / 8));
            return hashed;
        }

        private static async Task SeedOpenIddictClientsAsync(IServiceProvider serviceProvider, IConfiguration configuration, ILogger logger)
        {
            var manager = serviceProvider.GetRequiredService<IOpenIddictApplicationManager>();

            var app = await manager.FindByClientIdAsync("rfe-auth-app");
            // Also clean up old client ID if it still exists
            var oldApp = await manager.FindByClientIdAsync("mock-external-app");
            if (oldApp != null) { await manager.DeleteAsync(oldApp); }

            var authAppRedirectUris = BuildClientRedirectUris(configuration, new[]
            {
                "https://oauth.pstmn.io/v1/callback",
                "http://localhost:3001/oauth-callback",
                "https://localhost:3001/oauth-callback",
                "https://localhost:5173/oauth-callback"
            });
            var authAppPostLogoutUris = BuildClientPostLogoutRedirectUris(configuration, new[]
            {
                "http://localhost:3001",
                "https://localhost:3001",
                "https://localhost:5173"
            });

            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = "rfe-auth-app",
                DisplayName = "RFE Auth App",
                ClientType = OpenIddictConstants.ClientTypes.Public,
                Permissions =
                {
                    OpenIddictConstants.Permissions.Endpoints.Authorization,
                    OpenIddictConstants.Permissions.Endpoints.Token,
                    OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                    OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                    OpenIddictConstants.Permissions.ResponseTypes.Code,
                    OpenIddictConstants.Permissions.Scopes.Email,
                    OpenIddictConstants.Permissions.Scopes.Profile,
                    OpenIddictConstants.Permissions.Prefixes.Scope + "openid",
                    OpenIddictConstants.Permissions.Prefixes.Scope + "api"
                }
            };
            foreach (var uri in authAppRedirectUris)
            {
                descriptor.RedirectUris.Add(uri);
            }
            foreach (var uri in authAppPostLogoutUris)
            {
                descriptor.PostLogoutRedirectUris.Add(uri);
            }

            if (app == null)
            {
                await manager.CreateAsync(descriptor);
            }
            else
            {
                await manager.UpdateAsync(app, descriptor);
            }

            // Seed rfe-glam-app (third-party client)
            var glamApp = await manager.FindByClientIdAsync("rfe-glam-app");
            var glamRedirectUris = BuildClientRedirectUris(configuration, new[]
            {
                "http://localhost:3000/oauth-callback",
                "http://localhost:5173/oauth-callback",
                "https://localhost:5173/oauth-callback",
                "http://localhost:6000/oauth-callback",
                "https://localhost:6000/oauth-callback"
            });
            var glamPostLogoutUris = BuildClientPostLogoutRedirectUris(configuration, new[]
            {
                "http://localhost:3000",
                "http://localhost:5173",
                "https://localhost:5173",
                "http://localhost:6000",
                "https://localhost:6000"
            });

            var glamDescriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = "rfe-glam-app",
                DisplayName = "RFE Glam App",
                ClientType = OpenIddictConstants.ClientTypes.Public,
                Permissions =
                {
                    OpenIddictConstants.Permissions.Endpoints.Authorization,
                    OpenIddictConstants.Permissions.Endpoints.Token,
                    OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                    OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                    OpenIddictConstants.Permissions.ResponseTypes.Code,
                    OpenIddictConstants.Permissions.Scopes.Email,
                    OpenIddictConstants.Permissions.Scopes.Profile,
                    OpenIddictConstants.Permissions.Prefixes.Scope + "openid"
                }
            };
            foreach (var uri in glamRedirectUris)
            {
                glamDescriptor.RedirectUris.Add(uri);
            }
            foreach (var uri in glamPostLogoutUris)
            {
                glamDescriptor.PostLogoutRedirectUris.Add(uri);
            }

            if (glamApp == null)
            {
                await manager.CreateAsync(glamDescriptor);
            }
            else
            {
                await manager.UpdateAsync(glamApp, glamDescriptor);
            }

            // Clean up old client ID if it exists
            var oldAgentApp = await manager.FindByClientIdAsync("antigravity-agent");
            if (oldAgentApp != null) { await manager.DeleteAsync(oldAgentApp); }

            // Seed rfe-visualise (third-party client)
            var visualiseApp = await manager.FindByClientIdAsync("rfe-visualise");
            var visualiseDescriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = "rfe-visualise",
                DisplayName = "RFE Visualise Super Memory",
                ClientType = OpenIddictConstants.ClientTypes.Public,
                Permissions =
                {
                    OpenIddictConstants.Permissions.Endpoints.Authorization,
                    OpenIddictConstants.Permissions.Endpoints.Token,
                    OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                    OpenIddictConstants.Permissions.GrantTypes.RefreshToken,
                    OpenIddictConstants.Permissions.ResponseTypes.Code,
                    OpenIddictConstants.Permissions.Scopes.Email,
                    OpenIddictConstants.Permissions.Scopes.Profile,
                    OpenIddictConstants.Permissions.Prefixes.Scope + "openid"
                },
                RedirectUris =
                {
                    new Uri("http://localhost:3333/oauth-callback"),
                    new Uri("http://127.0.0.1:3333/oauth-callback")
                }
            };

            if (visualiseApp == null)
            {
                await manager.CreateAsync(visualiseDescriptor);
            }
            else
            {
                await manager.UpdateAsync(visualiseApp, visualiseDescriptor);
            }

            logger?.LogInformation(
                "Seeded OpenIddict clients with {AuthRedirectCount} redirect URIs for rfe-auth-app and {GlamRedirectCount} redirect URIs for rfe-glam-app.",
                descriptor.RedirectUris.Count,
                glamDescriptor.RedirectUris.Count);
        }
    }
}
