using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RFE.Auth.API.Controllers;
using Swashbuckle.AspNetCore.Swagger;

namespace RFE.Auth.Tests
{
    [TestFixture]
    public class McpControllerTests
    {
        private static McpController CreateController(string jsonBody, ISwaggerProvider? swaggerProvider = null)
        {
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Scheme = "https";
            httpContext.Request.Host = new HostString("rfe-auth-api.onrender.com");
            httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(jsonBody));

            return new McpController(swaggerProvider)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = httpContext
                }
            };
        }

        private static JObject ParseResponse(IActionResult actionResult)
        {
            Assert.That(actionResult, Is.InstanceOf<OkObjectResult>());
            var ok = (OkObjectResult)actionResult;
            return JObject.Parse(JsonConvert.SerializeObject(ok.Value));
        }

        private static ISwaggerProvider CreateMockSwaggerProvider()
        {
            var doc = new OpenApiDocument
            {
                Info = new OpenApiInfo
                {
                    Title = "RFE Auth & Identity API",
                    Version = "V1",
                    Description = "OAuth 2.1 + Product Key Licensing"
                },
                Paths = new OpenApiPaths
                {
                    ["/api/licenses/verify"] = new OpenApiPathItem
                    {
                        Operations =
                        {
                            [OperationType.Post] = new OpenApiOperation
                            {
                                OperationId = "Verify",
                                Summary = "Verify Product Key and mint ES256 lease",
                                Tags = new List<OpenApiTag> { new OpenApiTag { Name = "License" } }
                            }
                        }
                    },
                    ["/.well-known/license-jwks.json"] = new OpenApiPathItem
                    {
                        Operations =
                        {
                            [OperationType.Get] = new OpenApiOperation
                            {
                                OperationId = "GetJwks",
                                Summary = "ECDSA P-256 public JWKS",
                                Tags = new List<OpenApiTag> { new OpenApiTag { Name = "License" } }
                            }
                        }
                    },
                    ["/api/licenses"] = new OpenApiPathItem
                    {
                        Operations =
                        {
                            [OperationType.Post] = new OpenApiOperation
                            {
                                OperationId = "IssueLicense",
                                Summary = "Issue a new Product Key (AdminOnly)",
                                Tags = new List<OpenApiTag> { new OpenApiTag { Name = "License" } },
                                Security = new List<OpenApiSecurityRequirement> { new OpenApiSecurityRequirement() }
                            }
                        }
                    }
                }
            };

            var mock = new Mock<ISwaggerProvider>();
            mock.Setup(p => p.GetSwagger("v1", null, null)).Returns(doc);
            return mock.Object;
        }

        [Test]
        public async Task Initialize_ReturnsServerInfoAndCapabilities()
        {
            var controller = CreateController("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\"}");
            var response = ParseResponse(await controller.HandleJsonRpc());

            Assert.That(response["result"]?["serverInfo"]?["name"]?.ToString(), Is.EqualTo("rogthat7/rfe-auth-api"));
            Assert.That(response["result"]?["serverInfo"]?["version"]?.ToString(), Is.EqualTo("1.1.0"));
            Assert.That(response["result"]?["capabilities"]?["tools"], Is.Not.Null);
            Assert.That(response["result"]?["capabilities"]?["resources"], Is.Not.Null);
        }

        [Test]
        public async Task ToolsList_IncludesLicensingGuideAndSchemas()
        {
            var controller = CreateController("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}");
            var response = ParseResponse(await controller.HandleJsonRpc());

            var tools = response["result"]?["tools"] as JArray;
            Assert.That(tools, Is.Not.Null);
            Assert.That(tools!.Count, Is.EqualTo(4));

            var names = tools.Select(t => t["name"]?.ToString()).ToArray();
            Assert.That(names, Is.EquivalentTo(new[]
            {
                "summarize-openapi-specs",
                "search-openapi-operations",
                "get-integration-guide",
                "execute-request"
            }));

            foreach (var tool in tools)
            {
                Assert.That(tool["annotations"], Is.Not.Null);
                Assert.That(tool["outputSchema"], Is.Not.Null);
            }
        }

        [Test]
        public async Task SummarizeAndSearch_ReadLiveSwaggerOperations()
        {
            var swaggerProvider = CreateMockSwaggerProvider();

            var summarizeCtrl = CreateController(
                "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"summarize-openapi-specs\",\"arguments\":{}}}",
                swaggerProvider);
            var summarizeResp = ParseResponse(await summarizeCtrl.HandleJsonRpc());
            Assert.That(summarizeResp["result"]?["structuredContent"]?["operationCount"]?.Value<int>(), Is.EqualTo(3));
            Assert.That(summarizeResp["result"]?["content"]?[0]?["text"]?.ToString(), Does.Contain("/api/licenses/verify"));

            var searchCtrl = CreateController(
                "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"search-openapi-operations\",\"arguments\":{\"query\":\"jwks\"}}}",
                swaggerProvider);
            var searchResp = ParseResponse(await searchCtrl.HandleJsonRpc());
            var matches = searchResp["result"]?["structuredContent"]?["matches"] as JArray;
            Assert.That(matches, Is.Not.Null);
            Assert.That(matches!.Count, Is.EqualTo(1));
            Assert.That(matches[0]["path"]?.ToString(), Is.EqualTo("/.well-known/license-jwks.json"));
        }

        [Test]
        public async Task IntegrationGuideAndResources_ExposeProductKeyLicensingDocs()
        {
            var guideCtrl = CreateController(
                "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"get-integration-guide\",\"arguments\":{\"topic\":\"product-key-licensing\"}}}");
            var guideResp = ParseResponse(await guideCtrl.HandleJsonRpc());
            var guideText = guideResp["result"]?["content"]?[0]?["text"]?.ToString();
            Assert.That(guideText, Does.Contain("RfeAuthEnabled = false"));
            Assert.That(guideText, Does.Contain("/.well-known/license-jwks.json"));
            Assert.That(guideText, Does.Contain("POST /api/licenses/verify"));
            Assert.That(guideText, Does.Contain("/request-license"));
            Assert.That(guideText, Does.Contain("POST /api/licenses/requests"));
            Assert.That(guideText, Does.Contain("GET /api/licenses/requests/status"));
            Assert.That(guideText, Does.Contain("POST /api/licenses/requests/{requestId}/approve"));
            Assert.That(guideText, Does.Contain("POST /api/licenses/requests/{requestId}/reject"));

            var overviewCtrl = CreateController(
                "{\"jsonrpc\":\"2.0\",\"id\":51,\"method\":\"tools/call\",\"params\":{\"name\":\"get-integration-guide\",\"arguments\":{\"topic\":\"overview\"}}}");
            var overviewResp = ParseResponse(await overviewCtrl.HandleJsonRpc());
            var overviewText = overviewResp["result"]?["content"]?[0]?["text"]?.ToString();
            Assert.That(overviewText, Does.Contain("/request-license"));
            Assert.That(overviewText, Does.Contain("/api/licenses/requests"));

            var listCtrl = CreateController("{\"jsonrpc\":\"2.0\",\"id\":6,\"method\":\"resources/list\"}");
            var listResp = ParseResponse(await listCtrl.HandleJsonRpc());
            var resources = listResp["result"]?["resources"] as JArray;
            Assert.That(resources, Is.Not.Null);
            Assert.That(resources!.Select(r => r["uri"]?.ToString()), Does.Contain("rfe-auth://docs/product-key-licensing"));
            var licensingResource = resources.First(r => r["uri"]?.ToString() == "rfe-auth://docs/product-key-licensing");
            Assert.That(licensingResource["description"]?.ToString(), Does.Contain("/request-license"));

            var readCtrl = CreateController(
                "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"resources/read\",\"params\":{\"uri\":\"rfe-auth://docs/product-key-licensing\"}}");
            var readResp = ParseResponse(await readCtrl.HandleJsonRpc());
            var readText = readResp["result"]?["contents"]?[0]?["text"]?.ToString();
            Assert.That(readText, Does.Contain("rfe-license+jwt"));
            Assert.That(readText, Does.Contain("/request-license"));
            Assert.That(readText, Does.Contain("POST /api/licenses/requests"));
        }

        [Test]
        public async Task SearchOperations_StaticFallback_IncludesLicenseRequestEndpoints()
        {
            var ctrl = CreateController(
                "{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"tools/call\",\"params\":{\"name\":\"search-openapi-operations\",\"arguments\":{\"query\":\"requests\"}}}");
            var resp = ParseResponse(await ctrl.HandleJsonRpc());
            var matches = resp["result"]?["structuredContent"]?["matches"] as JArray;
            Assert.That(matches, Is.Not.Null);

            var pathsAndMethods = matches!.Select(m => $"{m["method"]} {m["path"]}").ToArray();
            Assert.That(pathsAndMethods, Does.Contain("POST /api/licenses/requests"));
            Assert.That(pathsAndMethods, Does.Contain("GET /api/licenses/requests/status"));
            Assert.That(pathsAndMethods, Does.Contain("GET /api/licenses/requests"));
            Assert.That(pathsAndMethods, Does.Contain("POST /api/licenses/requests/{requestId}/approve"));
            Assert.That(pathsAndMethods, Does.Contain("POST /api/licenses/requests/{requestId}/reject"));
        }

        [Test]
        public async Task ExecuteRequest_UnknownOperationReturnsIsErrorTrue()
        {
            var swaggerProvider = CreateMockSwaggerProvider();
            var ctrl = CreateController(
                "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"tools/call\",\"params\":{\"name\":\"execute-request\",\"arguments\":{\"operationId\":\"DoesNotExist\"}}}",
                swaggerProvider);
            var resp = ParseResponse(await ctrl.HandleJsonRpc());
            Assert.That(resp["result"]?["isError"]?.Value<bool>(), Is.True);
        }
    }
}
