using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using OpenIddict.Abstractions;
using RFE.Auth.API.Controllers;
using RFE.Auth.API.Models.User;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.License;
using RFE.Auth.Core.Models.Role;

namespace RFE.Auth.Tests
{
    [TestFixture]
    public class ApplicationControllerTests
    {
        private Mock<DatabaseContext> _contextMock;
        private Mock<IOpenIddictApplicationManager> _appManagerMock;
        private ApplicationController _controller;

        [SetUp]
        public void Setup()
        {
            _contextMock = new Mock<DatabaseContext>(new DbContextOptions<DatabaseContext>());
            _appManagerMock = new Mock<IOpenIddictApplicationManager>();
            _controller = new ApplicationController(_contextMock.Object, _appManagerMock.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext()
                }
            };
        }

        [Test]
        public void ControllerActions_HaveExpectedAuthorizationAttributes()
        {
            var controllerType = typeof(ApplicationController);

            var adminMethods = new[]
            {
                nameof(ApplicationController.CreateApplication),
                nameof(ApplicationController.DeleteApplication)
            };

            foreach (var methodName in adminMethods)
            {
                var method = controllerType.GetMethod(methodName);
                Assert.That(method, Is.Not.Null, $"Missing method {methodName}");
                var auth = method!.GetCustomAttribute<AuthorizeAttribute>();
                Assert.That(auth, Is.Not.Null, $"{methodName} must require authorization");
                Assert.That(auth!.Policy, Is.EqualTo("AdminOnly"), $"{methodName} must use AdminOnly policy");
                Assert.That(method.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Null, $"{methodName} must not allow anonymous access");
            }

            var getMethod = controllerType.GetMethod(nameof(ApplicationController.GetApplications));
            Assert.That(getMethod, Is.Not.Null);
            Assert.That(getMethod!.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Not.Null, "GetApplications must remain public for /register");
            Assert.That(getMethod.GetCustomAttribute<AuthorizeAttribute>(), Is.Null, "GetApplications must not have [Authorize]");
        }

        [Test]
        public async Task CreateApplication_WithNullOrEmptyAppId_ReturnsBadRequest()
        {
            var nullResult = await _controller.CreateApplication(null) as BadRequestObjectResult;
            Assert.That(nullResult, Is.Not.Null);
            Assert.That(nullResult!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var emptyResult = await _controller.CreateApplication(new CreateApplicationDto { AppId = "" }) as BadRequestObjectResult;
            Assert.That(emptyResult, Is.Not.Null);
            Assert.That(emptyResult!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        }

        [Test]
        public async Task CreateApplication_WithValidPayload_SavesAppAndCreatesOpenIddictClient()
        {
            var apps = new List<Application>();
            var roles = new List<Roles>
            {
                new Roles { RoleId = Guid.NewGuid(), RoleName = "Admin" }
            };
            var appRoles = new List<AppRole>();

            _contextMock.Setup(c => c.Apps).Returns(CreateMockDbSet(apps).Object);
            _contextMock.Setup(c => c.Roles).Returns(CreateMockDbSet(roles).Object);
            _contextMock.Setup(c => c.AppRoles).Returns(CreateMockDbSet(appRoles).Object);
            _contextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

            _appManagerMock.Setup(m => m.FindByClientIdAsync("sa-gallery", It.IsAny<CancellationToken>()))
                .Returns(new ValueTask<object?>((object?)null));
            _appManagerMock.Setup(m => m.CreateAsync(It.IsAny<OpenIddictApplicationDescriptor>(), It.IsAny<CancellationToken>()))
                .Returns(new ValueTask<object>(new object()));

            var result = await _controller.CreateApplication(new CreateApplicationDto
            {
                AppId = "sa-gallery",
                DisplayName = "SA Gallery",
                Description = "Gallery app",
                AllowedRoles = new List<string> { "Admin", "app-user" }
            }) as OkObjectResult;

            Assert.That(result, Is.Not.Null);
            Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(apps, Has.Count.EqualTo(1));
            Assert.That(apps[0].AppName, Is.EqualTo("sa-gallery"));
            Assert.That(roles.Any(r => r.RoleName == "app-user"), Is.True);
            Assert.That(appRoles, Has.Count.EqualTo(2));
            _appManagerMock.Verify(m => m.CreateAsync(
                It.Is<OpenIddictApplicationDescriptor>(d => d.ClientId == "sa-gallery" && d.DisplayName == "SA Gallery"),
                It.IsAny<CancellationToken>()), Times.Once);
        }

        [Test]
        public async Task DeleteApplication_WhenNotFound_Returns404()
        {
            var apps = new List<Application>();
            _contextMock.Setup(c => c.Apps).Returns(CreateMockDbSet(apps).Object);

            var result = await _controller.DeleteApplication("missing-app") as NotFoundObjectResult;

            Assert.That(result, Is.Not.Null);
            Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }

        [Test]
        public async Task DeleteApplication_WhenLicensesExist_Returns409Conflict_AndPreservesApplication()
        {
            var appGuid = Guid.NewGuid();
            var apps = new List<Application>
            {
                new Application { AppId = appGuid, AppName = "sa-gallery", DisplayName = "SA Gallery" }
            };
            var licenses = new List<AppLicense>
            {
                new AppLicense
                {
                    LicenseId = Guid.NewGuid(),
                    AppId = appGuid,
                    KeyPrefix = "rfe_lic_abc12345",
                    KeyHash = "hash",
                    Status = "Active"
                }
            };

            var appsSetMock = CreateMockDbSet(apps);
            var licensesSetMock = CreateMockDbSet(licenses);

            _contextMock.Setup(c => c.Apps).Returns(appsSetMock.Object);
            _contextMock.Setup(c => c.AppLicenses).Returns(licensesSetMock.Object);

            var result = await _controller.DeleteApplication("sa-gallery") as ConflictObjectResult;

            Assert.That(result, Is.Not.Null);
            Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            var json = JObject.Parse(JsonConvert.SerializeObject(result.Value));
            Assert.That(json["success"]?.Value<bool>(), Is.False);
            Assert.That(json["message"]?.Value<string>(), Does.Contain("issued licenses"));

            appsSetMock.Verify(s => s.Remove(It.IsAny<Application>()), Times.Never);
            _contextMock.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            _appManagerMock.Verify(m => m.DeleteAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Test]
        public async Task DeleteApplication_WhenLicenseRequestsExist_Returns409Conflict_AndPreservesApplication()
        {
            var appGuid = Guid.NewGuid();
            var apps = new List<Application>
            {
                new Application { AppId = appGuid, AppName = "sa-gallery", DisplayName = "SA Gallery" }
            };
            var licenses = new List<AppLicense>();
            var licenseRequests = new List<AppLicenseRequest>
            {
                new AppLicenseRequest
                {
                    RequestId = Guid.NewGuid(),
                    AppId = appGuid,
                    RequesterName = "Jane Doe",
                    RequesterEmail = "jane@studio.com",
                    TrackingCodeHash = "hash",
                    Status = "Pending"
                }
            };

            var appsSetMock = CreateMockDbSet(apps);
            _contextMock.Setup(c => c.Apps).Returns(appsSetMock.Object);
            _contextMock.Setup(c => c.AppLicenses).Returns(CreateMockDbSet(licenses).Object);
            _contextMock.Setup(c => c.AppLicenseRequests).Returns(CreateMockDbSet(licenseRequests).Object);

            var result = await _controller.DeleteApplication("sa-gallery") as ConflictObjectResult;

            Assert.That(result, Is.Not.Null);
            Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            var json = JObject.Parse(JsonConvert.SerializeObject(result.Value));
            Assert.That(json["success"]?.Value<bool>(), Is.False);
            Assert.That(json["message"]?.Value<string>(), Does.Contain("license requests"));

            appsSetMock.Verify(s => s.Remove(It.IsAny<Application>()), Times.Never);
            _contextMock.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            _appManagerMock.Verify(m => m.DeleteAsync(It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Test]
        public async Task DeleteApplication_WhenNoLicensesExist_DeletesAppAndOpenIddictClient()
        {
            var appGuid = Guid.NewGuid();
            var apps = new List<Application>
            {
                new Application { AppId = appGuid, AppName = "sa-gallery", DisplayName = "SA Gallery" }
            };
            var licenses = new List<AppLicense>();
            var licenseRequests = new List<AppLicenseRequest>();
            var appRoles = new List<AppRole>
            {
                new AppRole { AppId = appGuid, RoleId = Guid.NewGuid() }
            };

            var appsSetMock = CreateMockDbSet(apps);
            var oidcClient = new object();

            _contextMock.Setup(c => c.Apps).Returns(appsSetMock.Object);
            _contextMock.Setup(c => c.AppLicenses).Returns(CreateMockDbSet(licenses).Object);
            _contextMock.Setup(c => c.AppLicenseRequests).Returns(CreateMockDbSet(licenseRequests).Object);
            _contextMock.Setup(c => c.AppRoles).Returns(CreateMockDbSet(appRoles).Object);
            _contextMock.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

            _appManagerMock.Setup(m => m.FindByClientIdAsync("sa-gallery", It.IsAny<CancellationToken>()))
                .Returns(new ValueTask<object?>(oidcClient));
            _appManagerMock.Setup(m => m.DeleteAsync(oidcClient, It.IsAny<CancellationToken>()))
                .Returns(ValueTask.CompletedTask);

            var result = await _controller.DeleteApplication("sa-gallery") as OkObjectResult;

            Assert.That(result, Is.Not.Null);
            Assert.That(result!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(apps, Is.Empty);
            Assert.That(appRoles, Is.Empty);
            _appManagerMock.Verify(m => m.DeleteAsync(oidcClient, It.IsAny<CancellationToken>()), Times.Once);
        }

        private static Mock<DbSet<T>> CreateMockDbSet<T>(List<T> data) where T : class
        {
            var queryable = data.AsQueryable();
            var mockSet = new Mock<DbSet<T>>();

            mockSet.As<IAsyncEnumerable<T>>()
                .Setup(m => m.GetAsyncEnumerator(It.IsAny<CancellationToken>()))
                .Returns(() => new TestAsyncEnumerator<T>(queryable.GetEnumerator()));

            mockSet.As<IQueryable<T>>()
                .Setup(m => m.Provider)
                .Returns(new TestAsyncQueryProvider<T>(queryable.Provider));
            mockSet.As<IQueryable<T>>().Setup(m => m.Expression).Returns(queryable.Expression);
            mockSet.As<IQueryable<T>>().Setup(m => m.ElementType).Returns(queryable.ElementType);
            mockSet.As<IQueryable<T>>().Setup(m => m.GetEnumerator()).Returns(() => data.GetEnumerator());

            mockSet.Setup(m => m.Add(It.IsAny<T>())).Callback<T>(data.Add);
            mockSet.Setup(m => m.Remove(It.IsAny<T>())).Callback<T>(item => data.Remove(item));
            mockSet.Setup(m => m.RemoveRange(It.IsAny<IEnumerable<T>>()))
                .Callback<IEnumerable<T>>(items =>
                {
                    foreach (var item in items.ToList())
                    {
                        data.Remove(item);
                    }
                });

            return mockSet;
        }

        private sealed class TestAsyncQueryProvider<TEntity> : IAsyncQueryProvider
        {
            private readonly IQueryProvider _inner;

            public TestAsyncQueryProvider(IQueryProvider inner)
            {
                _inner = inner;
            }

            public IQueryable CreateQuery(Expression expression) =>
                new TestAsyncEnumerable<TEntity>(expression);

            public IQueryable<TElement> CreateQuery<TElement>(Expression expression) =>
                new TestAsyncEnumerable<TElement>(expression);

            public object Execute(Expression expression) =>
                _inner.Execute(expression)!;

            public TResult Execute<TResult>(Expression expression) =>
                _inner.Execute<TResult>(expression);

            public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            {
                var expectedResultType = typeof(TResult).GetGenericArguments()[0];
                var executionResult = typeof(IQueryProvider)
                    .GetMethod(
                        name: nameof(IQueryProvider.Execute),
                        genericParameterCount: 1,
                        types: new[] { typeof(Expression) })!
                    .MakeGenericMethod(expectedResultType)
                    .Invoke(this, new object[] { expression });

                return (TResult)typeof(Task).GetMethod(nameof(Task.FromResult))!
                    .MakeGenericMethod(expectedResultType)
                    .Invoke(null, new[] { executionResult })!;
            }
        }

        private sealed class TestAsyncEnumerable<T> : EnumerableQuery<T>, IAsyncEnumerable<T>, IQueryable<T>
        {
            public TestAsyncEnumerable(Expression expression) : base(expression) { }

            public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
                new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());

            IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);
        }

        private sealed class TestAsyncEnumerator<T> : IAsyncEnumerator<T>
        {
            private readonly IEnumerator<T> _inner;

            public TestAsyncEnumerator(IEnumerator<T> inner)
            {
                _inner = inner;
            }

            public T Current => _inner.Current;

            public ValueTask DisposeAsync()
            {
                _inner.Dispose();
                return ValueTask.CompletedTask;
            }

            public ValueTask<bool> MoveNextAsync() => new ValueTask<bool>(_inner.MoveNext());
        }
    }
}
