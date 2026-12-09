
using Microsoft.EntityFrameworkCore;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.License;
using RFE.Auth.Core.Models.Role;
using RFE.Auth.Core.Models.User;

namespace RFE.Auth.API.Models.User
{
    public class DatabaseContext : DbContext
    {
        public DatabaseContext(DbContextOptions<DatabaseContext> options) : base(options)
        {
            
        }
        public virtual DbSet<AuthUser> AuthUsers {get; set;}
        public virtual DbSet<AppPermission> AppPermissions {get; set;}
        public virtual DbSet<Roles> Roles {get; set;}
        public virtual DbSet<UserRole> UserRoles {get; set;}
        public virtual DbSet<Application> Apps {get; set;}
        public virtual DbSet<AppRole> AppRoles {get; set;}
        public virtual DbSet<UserAppPermission> UserAppPermissions {get; set;}
        public virtual DbSet<AppLicense> AppLicenses {get; set;}
        public virtual DbSet<AppLicenseActivation> AppLicenseActivations {get; set;}
        public virtual DbSet<AppLicenseRequest> AppLicenseRequests {get; set;}

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.UseOpenIddict();

            modelBuilder.Entity<AppLicense>(entity =>
            {
                entity.HasOne(l => l.Application)
                    .WithMany()
                    .HasForeignKey(l => l.AppId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<AppLicenseActivation>(entity =>
            {
                entity.HasOne(a => a.License)
                    .WithMany(l => l.Activations)
                    .HasForeignKey(a => a.LicenseId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<AppLicenseRequest>(entity =>
            {
                entity.HasOne(r => r.Application)
                    .WithMany()
                    .HasForeignKey(r => r.AppId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(r => r.IssuedLicense)
                    .WithMany()
                    .HasForeignKey(r => r.IssuedLicenseId)
                    .OnDelete(DeleteBehavior.SetNull);
            });
        }
    }
}