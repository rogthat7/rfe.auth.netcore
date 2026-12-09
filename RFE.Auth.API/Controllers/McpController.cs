using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;
using Microsoft.OpenApi.Extensions;
using Microsoft.OpenApi.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Swashbuckle.AspNetCore.Swagger;

namespace RFE.Auth.API.Controllers
{
    /// <summary>
    /// Native Model Context Protocol (MCP) SSE and JSON-RPC 2.0 endpoint exposing live OpenAPI discovery,
    /// integration guides (OAuth 2.1 + PKCE and Product Key Licensing), and OpenAPI operation execution.
    /// </summary>
    [ApiController]
    [AllowAnonymous]
    public class McpController : ControllerBase
    {
        private readonly ISwaggerProvider _swaggerProvider;
        private readonly IHttpClientFactory _httpClientFactory;

        public McpController(ISwaggerProvider swaggerProvider = null, IHttpClientFactory httpClientFactory = null)
        {
            _swaggerProvider = swaggerProvider;
            _httpClientFactory = httpClientFactory;
        }

        [HttpGet("sse")]
        [HttpGet("mcp/sse")]
        [HttpGet("mcp")]
        public async Task GetSse()
        {
            var response = HttpContext.Response;
            response.Headers["Content-Type"] = "text/event-stream";
            response.Headers["Cache-Control"] = "no-cache";
            response.Headers["Connection"] = "keep-alive";
            response.Headers["Access-Control-Allow-Origin"] = "*";

            var sessionId = Guid.NewGuid().ToString("N");
            var scheme = HttpContext.Request.Scheme;
            var host = HttpContext.Request.Host.Value;
            var endpointUrl = $"{scheme}://{host}/mcp/messages?sessionId={sessionId}";

            var endpointMessage = $"event: endpoint\ndata: {endpointUrl}\n\n";
            var bytes = Encoding.UTF8.GetBytes(endpointMessage);
            await response.Body.WriteAsync(bytes, 0, bytes.Length);
            await response.Body.FlushAsync();

            try
            {
                await Task.Delay(-1, HttpContext.RequestAborted);
            }
            catch (TaskCanceledException)
            {
                // Client disconnected cleanly
            }
        }

        [HttpPost("sse")]
        [HttpPost("mcp/sse")]
        [HttpPost("mcp")]
        [HttpPost("mcp/messages")]
        [HttpPost("messages")]
        public async Task<IActionResult> HandleJsonRpc()
        {
            string body;
            using (var reader = new StreamReader(HttpContext.Request.Body, Encoding.UTF8))
            {
                body = await reader.ReadToEndAsync();
            }

            if (string.IsNullOrWhiteSpace(body))
            {
                return BadRequest(new { jsonrpc = "2.0", error = new { code = -32700, message = "Parse error: empty request body" }, id = (object)null });
            }

            JObject request;
            try
            {
                request = JObject.Parse(body);
            }
            catch (Exception ex)
            {
                return BadRequest(new { jsonrpc = "2.0", error = new { code = -32700, message = $"Parse error: {ex.Message}" }, id = (object)null });
            }

            var id = request["id"];
            var method = request["method"]?.ToString();
            var @params = request["params"] as JObject;

            if (string.IsNullOrEmpty(method))
            {
                return BadRequest(new { jsonrpc = "2.0", error = new { code = -32600, message = "Invalid Request: missing method" }, id });
            }

            switch (method)
            {
                case "initialize":
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new
                        {
                            protocolVersion = "2024-11-05",
                            capabilities = new
                            {
                                tools = new { listChanged = false },
                                resources = new { subscribe = false, listChanged = false },
                                prompts = new { listChanged = false }
                            },
                            serverInfo = new
                            {
                                name = "rogthat7/rfe-auth-api",
                                title = "RFE Auth & Identity MCP Server",
                                version = "1.1.0"
                            }
                        }
                    });

                case "notifications/initialized":
                    return Ok();

                case "ping":
                    return Ok(new { jsonrpc = "2.0", id, result = new object() });

                case "tools/list":
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new
                        {
                            tools = GetToolsList()
                        }
                    });

                case "tools/call":
                    var toolName = @params?["name"]?.ToString();
                    var arguments = @params?["arguments"] as JObject;
                    var toolResult = await ExecuteToolCallAsync(toolName, arguments);
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = toolResult
                    });

                case "resources/list":
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new
                        {
                            resources = GetResourcesList()
                        }
                    });

                case "resources/read":
                    var uri = @params?["uri"]?.ToString();
                    var resourceResult = ReadResource(uri);
                    if (resourceResult == null)
                    {
                        return Ok(new
                        {
                            jsonrpc = "2.0",
                            id,
                            error = new { code = -32602, message = $"Resource not found: {uri}" }
                        });
                    }
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = resourceResult
                    });

                case "prompts/list":
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        result = new { prompts = Array.Empty<object>() }
                    });

                default:
                    return Ok(new
                    {
                        jsonrpc = "2.0",
                        id,
                        error = new { code = -32601, message = $"Method not found: {method}" }
                    });
            }
        }

        private OpenApiDocument GetOpenApiDocument()
        {
            if (_swaggerProvider == null)
            {
                return null;
            }

            try
            {
                return _swaggerProvider.GetSwagger("v1");
            }
            catch
            {
                return null;
            }
        }

        private static object[] GetResourcesList()
        {
            return new object[]
            {
                new
                {
                    uri = "rfe-auth://docs/overview",
                    name = "RFE Auth Service Overview",
                    description = "Capabilities, endpoints, authentication schemes, and architecture summary for AI clients.",
                    mimeType = "text/markdown"
                },
                new
                {
                    uri = "rfe-auth://docs/oauth-pkce",
                    name = "OAuth 2.1 & PKCE Integration Guide",
                    description = "Authorization Code + PKCE integration guide for SPAs and backend APIs.",
                    mimeType = "text/markdown"
                },
                new
                {
                    uri = "rfe-auth://docs/product-key-licensing",
                    name = "Product Key & Signed Lease Integration Guide",
                    description = "Complete backend integration blueprint for RfeAuthEnabled = false apps (ES256 rfe-license+jwt, JWKS, refresh & 72h grace) plus the self-service License Request Portal (/request-license) and admin approval workflow.",
                    mimeType = "text/markdown"
                },
                new
                {
                    uri = "rfe-auth://openapi/v1",
                    name = "OpenAPI v1 Specification",
                    description = "Live Swagger/OpenAPI v1 specification JSON.",
                    mimeType = "application/json"
                }
            };
        }

        private object ReadResource(string uri)
        {
            if (string.IsNullOrWhiteSpace(uri))
            {
                return null;
            }

            switch (uri.Trim().ToLowerInvariant())
            {
                case "rfe-auth://docs/overview":
                    return new
                    {
                        contents = new[]
                        {
                            new
                            {
                                uri = "rfe-auth://docs/overview",
                                mimeType = "text/markdown",
                                text = BuildIntegrationGuideText("overview")
                            }
                        }
                    };
                case "rfe-auth://docs/oauth-pkce":
                    return new
                    {
                        contents = new[]
                        {
                            new
                            {
                                uri = "rfe-auth://docs/oauth-pkce",
                                mimeType = "text/markdown",
                                text = BuildIntegrationGuideText("oauth-pkce")
                            }
                        }
                    };
                case "rfe-auth://docs/product-key-licensing":
                    return new
                    {
                        contents = new[]
                        {
                            new
                            {
                                uri = "rfe-auth://docs/product-key-licensing",
                                mimeType = "text/markdown",
                                text = BuildIntegrationGuideText("product-key-licensing")
                            }
                        }
                    };
                case "rfe-auth://openapi/v1":
                    var doc = GetOpenApiDocument();
                    var json = doc != null
                        ? doc.SerializeAsJson(OpenApiSpecVersion.OpenApi3_0)
                        : JsonConvert.SerializeObject(new { error = "OpenAPI document provider unavailable." });
                    return new
                    {
                        contents = new[]
                        {
                            new
                            {
                                uri = "rfe-auth://openapi/v1",
                                mimeType = "application/json",
                                text = json
                            }
                        }
                    };
                default:
                    return null;
            }
        }

        private static object[] GetToolsList()
        {
            return new object[]
            {
                new
                {
                    name = "summarize-openapi-specs",
                    description = "Summarizes all live OpenAPI endpoints, authentication schemes, and licensing/OAuth capabilities for RFE Auth API.",
                    annotations = new
                    {
                        title = "Summarize OpenAPI Specification",
                        readOnlyHint = true,
                        destructive = false
                    },
                    inputSchema = new
                    {
                        type = "object",
                        properties = new { }
                    },
                    outputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            summary = new { type = "string", description = "Human-readable summary of API routes and capabilities" },
                            operationCount = new { type = "integer", description = "Total number of available OpenAPI operations" }
                        }
                    }
                },
                new
                {
                    name = "search-openapi-operations",
                    description = "Searches live OpenAPI endpoints by keyword, path, operationId, or controller tag.",
                    annotations = new
                    {
                        title = "Search Operations",
                        readOnlyHint = true,
                        destructive = false
                    },
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            query = new { type = "string", description = "Search keyword, path segment, or controller tag (e.g. licenses, jwks, authorize, applications)" }
                        },
                        required = new[] { "query" }
                    },
                    outputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            matches = new
                            {
                                type = "array",
                                description = "List of matching OpenAPI endpoint operations",
                                items = new { type = "object" }
                            }
                        }
                    }
                },
                new
                {
                    name = "get-integration-guide",
                    description = "Returns implementation-ready documentation for AI clients integrating with RFE Auth (OAuth 2.1 PKCE or Product Key & Signed ES256 License Leases for RfeAuthEnabled = false apps).",
                    annotations = new
                    {
                        title = "Get Integration Guide",
                        readOnlyHint = true,
                        destructive = false
                    },
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            topic = new
                            {
                                type = "string",
                                description = "Guide topic: 'overview', 'oauth-pkce', or 'product-key-licensing'"
                            }
                        }
                    },
                    outputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            topic = new { type = "string", description = "Resolved guide topic" },
                            guide = new { type = "string", description = "Markdown integration guide" }
                        }
                    }
                },
                new
                {
                    name = "execute-request",
                    description = "Executes an HTTP API call against a registered OpenAPI operation on the RFE Auth backend.",
                    annotations = new
                    {
                        title = "Execute API Request",
                        readOnlyHint = false,
                        destructive = false
                    },
                    inputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            operationId = new { type = "string", description = "OpenAPI operationId or 'METHOD /path' (e.g. 'GET /.well-known/license-jwks.json')" },
                            parameters = new { type = "object", description = "Path, query, or JSON body parameters for the operation" },
                            headers = new { type = "object", description = "Optional HTTP headers (e.g. Authorization: Bearer <token>)" }
                        },
                        required = new[] { "operationId" }
                    },
                    outputSchema = new
                    {
                        type = "object",
                        properties = new
                        {
                            statusCode = new { type = "integer", description = "HTTP response status code" },
                            data = new { type = "object", description = "Response payload data object" }
                        }
                    }
                }
            };
        }

        private async Task<object> ExecuteToolCallAsync(string name, JObject arguments)
        {
            switch (name)
            {
                case "summarize-openapi-specs":
                    return ExecuteSummarizeSpecs();
                case "search-openapi-operations":
                    return ExecuteSearchOperations(arguments?["query"]?.ToString() ?? string.Empty);
                case "get-integration-guide":
                    return ExecuteGetIntegrationGuide(arguments?["topic"]?.ToString() ?? "overview");
                case "execute-request":
                    return await ExecuteApiRequestAsync(arguments);
                default:
                    return ToolError($"Unknown tool: {name}");
            }
        }

        private object ExecuteSummarizeSpecs()
        {
            var doc = GetOpenApiDocument();
            if (doc == null)
            {
                const string fallbackSummary =
                    "RFE.Auth.API provides OAuth 2.1 / OIDC (/connect/authorize, /connect/token, /connect/userinfo), " +
                    "federated Google/GitHub login, User & OTP/Recovery (/api/auth/*), Application Registry (/api/applications, AdminOnly writes), " +
                    "Product Key Licensing & ES256 Signed Leases (/api/licenses, /api/licenses/verify, /api/licenses/deactivate, /.well-known/license-jwks.json), and Health (/health).";

                return ToolSuccess(
                    fallbackSummary,
                    new { summary = fallbackSummary, operationCount = 0 });
            }

            var operations = EnumerateOperations(doc).ToList();
            var tags = operations
                .SelectMany(o => o.Tags)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var sb = new StringBuilder();
            sb.AppendLine($"# {doc.Info?.Title ?? "RFE Auth & Identity API"} ({doc.Info?.Version ?? "V1"})");
            if (!string.IsNullOrWhiteSpace(doc.Info?.Description))
            {
                sb.AppendLine(doc.Info.Description);
            }
            sb.AppendLine();
            sb.AppendLine($"Total OpenAPI paths: {doc.Paths.Count}, operations: {operations.Count}");
            if (tags.Count > 0)
            {
                sb.AppendLine($"Controller tags: {string.Join(", ", tags)}");
            }
            sb.AppendLine();
            sb.AppendLine("Key capability endpoints:");
            foreach (var op in operations)
            {
                var authLabel = op.RequiresAuth ? " [Bearer Auth]" : " [Public / Key-Auth]";
                var opSummary = string.IsNullOrWhiteSpace(op.Summary) ? string.Empty : $" — {op.Summary}";
                sb.AppendLine($"- `{op.Method} {op.Path}`{authLabel}{opSummary}");
            }

            var summaryText = sb.ToString().TrimEnd();
            return ToolSuccess(
                summaryText,
                new { summary = summaryText, operationCount = operations.Count });
        }

        private object ExecuteSearchOperations(string query)
        {
            var doc = GetOpenApiDocument();
            if (doc == null)
            {
                var staticOps = new[]
                {
                    new { method = "GET", path = "/connect/authorize", operationId = "Authorize", summary = "OAuth 2.1 Authorization endpoint (PKCE)", requiresAuth = false },
                    new { method = "POST", path = "/connect/token", operationId = "Exchange", summary = "OAuth 2.1 Token endpoint", requiresAuth = false },
                    new { method = "GET", path = "/api/applications", operationId = "GetApplications", summary = "List registered applications", requiresAuth = false },
                    new { method = "POST", path = "/api/applications", operationId = "CreateApplication", summary = "Register application (AdminOnly)", requiresAuth = true },
                    new { method = "POST", path = "/api/licenses", operationId = "IssueLicense", summary = "Issue Product Key (AdminOnly)", requiresAuth = true },
                    new { method = "POST", path = "/api/licenses/requests", operationId = "SubmitRequest", summary = "Submit public Product Key request (rate-limited)", requiresAuth = false },
                    new { method = "GET", path = "/api/licenses/requests/status", operationId = "CheckStatus", summary = "Check Product Key request status via requestId + email/trackingCode", requiresAuth = false },
                    new { method = "GET", path = "/api/licenses/requests", operationId = "ListRequests", summary = "List Product Key requests (AdminOnly)", requiresAuth = true },
                    new { method = "POST", path = "/api/licenses/requests/{requestId}/approve", operationId = "ApproveRequest", summary = "Approve license request and issue Product Key (AdminOnly)", requiresAuth = true },
                    new { method = "POST", path = "/api/licenses/requests/{requestId}/reject", operationId = "RejectRequest", summary = "Reject license request (AdminOnly)", requiresAuth = true },
                    new { method = "POST", path = "/api/licenses/verify", operationId = "Verify", summary = "Verify Product Key and mint ES256 rfe-license+jwt lease", requiresAuth = false },
                    new { method = "POST", path = "/api/licenses/deactivate", operationId = "Deactivate", summary = "Release an instance activation seat", requiresAuth = false },
                    new { method = "GET", path = "/.well-known/license-jwks.json", operationId = "GetJwks", summary = "ECDSA P-256 public JWKS for offline lease verification", requiresAuth = false },
                    new { method = "GET", path = "/health", operationId = "Health", summary = "Service health check", requiresAuth = false }
                };

                var filtered = string.IsNullOrWhiteSpace(query)
                    ? staticOps
                    : staticOps.Where(o =>
                        o.path.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        o.summary.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        o.operationId.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();

                return ToolSuccess(
                    JsonConvert.SerializeObject(new { matches = filtered }, Formatting.Indented),
                    new { matches = filtered });
            }

            var trimmed = query?.Trim() ?? string.Empty;
            var matches = EnumerateOperations(doc)
                .Where(o => string.IsNullOrEmpty(trimmed)
                    || o.Path.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                    || o.Method.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(o.OperationId) && o.OperationId.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(o.Summary) && o.Summary.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                    || (!string.IsNullOrEmpty(o.Description) && o.Description.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                    || o.Tags.Any(t => t.Contains(trimmed, StringComparison.OrdinalIgnoreCase)))
                .Select(o => new
                {
                    method = o.Method,
                    path = o.Path,
                    operationId = o.OperationId,
                    summary = o.Summary,
                    requiresAuth = o.RequiresAuth,
                    tags = o.Tags
                })
                .ToArray();

            return ToolSuccess(
                JsonConvert.SerializeObject(new { matches }, Formatting.Indented),
                new { matches });
        }

        private static object ExecuteGetIntegrationGuide(string topic)
        {
            var normalized = string.IsNullOrWhiteSpace(topic)
                ? "overview"
                : topic.Trim().ToLowerInvariant();
            if (normalized != "oauth-pkce" && normalized != "product-key-licensing" && normalized != "overview")
            {
                normalized = "overview";
            }

            var guide = BuildIntegrationGuideText(normalized);
            return ToolSuccess(guide, new { topic = normalized, guide });
        }

        private async Task<object> ExecuteApiRequestAsync(JObject arguments)
        {
            var operationRef = arguments?["operationId"]?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(operationRef))
            {
                return ToolError("Missing required argument 'operationId'.");
            }

            var doc = GetOpenApiDocument();
            if (doc == null)
            {
                return ToolError("OpenAPI specification provider is not available in this context.");
            }

            var resolved = ResolveOperation(doc, operationRef);
            if (resolved == null)
            {
                return ToolError($"Unknown OpenAPI operation '{operationRef}'. Call search-openapi-operations first.");
            }

            if (_httpClientFactory == null || HttpContext?.Request?.Host.HasValue != true)
            {
                return ToolError("HTTP execution context is unavailable for execute-request.");
            }

            var parameters = arguments?["parameters"] as JObject ?? new JObject();
            var relativeUrl = BuildRelativeUrl(resolved.Path, resolved.Method, parameters, out var bodyPayload);

            var scheme = HttpContext.Request.Scheme;
            var host = HttpContext.Request.Host.Value;
            var targetUri = $"{scheme}://{host}{relativeUrl}";

            using var client = _httpClientFactory.CreateClient();
            using var msg = new HttpRequestMessage(new HttpMethod(resolved.Method), targetUri);

            var headers = arguments?["headers"] as JObject;
            if (headers != null)
            {
                foreach (var prop in headers.Properties())
                {
                    msg.Headers.TryAddWithoutValidation(prop.Name, prop.Value?.ToString() ?? string.Empty);
                }
            }
            else if (HttpContext.Request.Headers.TryGetValue("Authorization", out var authHeader))
            {
                msg.Headers.TryAddWithoutValidation("Authorization", authHeader.ToString());
            }

            if (bodyPayload != null && (resolved.Method == "POST" || resolved.Method == "PUT" || resolved.Method == "PATCH"))
            {
                msg.Content = new StringContent(bodyPayload.ToString(Formatting.None), Encoding.UTF8, "application/json");
            }

            using var response = await client.SendAsync(msg, HttpContext.RequestAborted);
            var rawBody = await response.Content.ReadAsStringAsync();

            object parsedData;
            try
            {
                parsedData = string.IsNullOrWhiteSpace(rawBody) ? new { } : JToken.Parse(rawBody);
            }
            catch
            {
                parsedData = new { text = rawBody };
            }

            var payload = new
            {
                statusCode = (int)response.StatusCode,
                data = parsedData
            };

            return new
            {
                content = new[]
                {
                    new
                    {
                        type = "text",
                        text = JsonConvert.SerializeObject(payload, Formatting.Indented)
                    }
                },
                structuredContent = payload,
                isError = !response.IsSuccessStatusCode
            };
        }

        private static string BuildRelativeUrl(string pathTemplate, string method, JObject parameters, out JObject bodyPayload)
        {
            var resolvedPath = pathTemplate;
            var remaining = new JObject();

            foreach (var prop in parameters.Properties())
            {
                var token = "{" + prop.Name + "}";
                if (resolvedPath.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    resolvedPath = ReplaceOrdinalIgnoreCase(resolvedPath, token, Uri.EscapeDataString(prop.Value?.ToString() ?? string.Empty));
                }
                else
                {
                    remaining[prop.Name] = prop.Value;
                }
            }

            if (method == "GET" || method == "DELETE")
            {
                bodyPayload = null;
                if (!remaining.HasValues)
                {
                    return resolvedPath;
                }

                var queryParts = remaining.Properties()
                    .Select(p => $"{Uri.EscapeDataString(p.Name)}={Uri.EscapeDataString(p.Value?.ToString() ?? string.Empty)}");
                return $"{resolvedPath}?{string.Join("&", queryParts)}";
            }

            bodyPayload = remaining["body"] as JObject ?? remaining;
            return resolvedPath;
        }

        private static string ReplaceOrdinalIgnoreCase(string input, string oldValue, string newValue)
        {
            var idx = input.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return input;
            }
            return string.Concat(input.Substring(0, idx), newValue, input.Substring(idx + oldValue.Length));
        }

        private static IEnumerable<OpenApiOperationDescriptor> EnumerateOperations(OpenApiDocument doc)
        {
            if (doc?.Paths == null)
            {
                yield break;
            }

            foreach (var pathPair in doc.Paths)
            {
                if (pathPair.Value?.Operations == null)
                {
                    continue;
                }

                foreach (var opPair in pathPair.Value.Operations)
                {
                    var op = opPair.Value;
                    var requiresAuth = (op.Security != null && op.Security.Count > 0)
                        || (op.Summary?.Contains("AdminOnly", StringComparison.OrdinalIgnoreCase) == true);

                    yield return new OpenApiOperationDescriptor
                    {
                        Method = opPair.Key.ToString().ToUpperInvariant(),
                        Path = pathPair.Key,
                        OperationId = op.OperationId,
                        Summary = op.Summary,
                        Description = op.Description,
                        RequiresAuth = requiresAuth,
                        Tags = op.Tags?.Select(t => t.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToArray()
                               ?? Array.Empty<string>()
                    };
                }
            }
        }

        private static OpenApiOperationDescriptor ResolveOperation(OpenApiDocument doc, string operationRef)
        {
            var ops = EnumerateOperations(doc).ToList();
            var byId = ops.FirstOrDefault(o => string.Equals(o.OperationId, operationRef, StringComparison.OrdinalIgnoreCase));
            if (byId != null)
            {
                return byId;
            }

            var parts = operationRef.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2)
            {
                return ops.FirstOrDefault(o =>
                    string.Equals(o.Method, parts[0], StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(o.Path, parts[1], StringComparison.OrdinalIgnoreCase));
            }

            return ops.FirstOrDefault(o => string.Equals(o.Path, operationRef, StringComparison.OrdinalIgnoreCase));
        }

        private static object ToolSuccess(string text, object structuredContent)
        {
            return new
            {
                content = new[]
                {
                    new { type = "text", text }
                },
                structuredContent,
                isError = false
            };
        }

        private static object ToolError(string message)
        {
            return new
            {
                content = new[]
                {
                    new { type = "text", text = message }
                },
                isError = true
            };
        }

        private static string BuildIntegrationGuideText(string topic)
        {
            if (topic == "oauth-pkce")
            {
                return
@"# RFE Auth — OAuth 2.1 & PKCE Integration Guide

1. **Discovery:** `GET /.well-known/openid-configuration` and `GET /.well-known/jwks`
2. **Authorize (SPA / Public Client):**
   - `GET /connect/authorize?client_id=<appId>&response_type=code&redirect_uri=<registered_uri>&scope=openid+profile+email&code_challenge=<S256>&code_challenge_method=S256&state=<state>`
   - Optional `&provider=Google` or `&provider=GitHub` to jump straight to federated login.
3. **Token Exchange:**
   - `POST /connect/token` (`application/x-www-form-urlencoded`: `grant_type=authorization_code`, `client_id`, `code`, `redirect_uri`, `code_verifier`).
4. **User Info & Roles:**
   - `GET /connect/userinfo` with `Authorization: Bearer <access_token>` returns `{ sub, name, email, roles }`.
5. **App Registration (`AdminOnly`):**
   - `POST /api/applications` (requires `AdminOnly` Bearer token) creates the app record and registers the OpenIddict public PKCE client.";
            }

            if (topic == "product-key-licensing")
            {
                return
@"# RFE Auth — Product Key & Signed License Lease Guide (`RfeAuthEnabled = false`)

Use this when a client app (e.g. `sa-gallery`) owns its own local admin/user authentication (`RfeAuthEnabled = false`) but must still validate an active vendor Product Key with `rfe-auth`.

## 1. Endpoints
- `POST /api/licenses` *(AdminOnly)*: Issue a 256-bit `rfe_lic_...` Product Key bound to an `appId` (plaintext shown once).
- `GET /api/licenses`, `GET /api/licenses/{id}`, `PATCH /api/licenses/{id}`, `POST /api/licenses/{id}/revoke`, `DELETE /api/licenses/{id}/activations/{activationId}` *(AdminOnly)*.
- `POST /api/licenses/verify` *(Public / Key-Authenticated)*:
  - Body: `{ ""productKey"": ""rfe_lic_..."", ""appId"": ""sa-gallery"", ""instanceId"": ""<stable-persisted-id>"", ""origin"": ""https://..."", ""appVersion"": ""1.0.0"" }`
  - Returns: `{ ""success"": true, ""data"": { ""valid"": true, ""leaseToken"": ""<ES256 JWT>"", ""expiresAt"": ""..."", ""leaseTtlSeconds"": 86400, ""graceSeconds"": 259200, ""license"": { ... } } }`
- `POST /api/licenses/deactivate` *(Public / Key-Authenticated)*: `{ ""productKey"", ""appId"", ""instanceId"" }` releases a seat.
- `GET /.well-known/license-jwks.json` *(Public)*: ECDSA P-256 (`ES256`) JWKS for offline lease verification (`Cache-Control: public, max-age=3600`).

## 2. Signed Lease JWT Contract (`rfe-license+jwt`, `ES256`)
- Verify signature against `/.well-known/license-jwks.json` (and optional pinned fallback JWKS).
- Claims: `iss`, `aud` (`appId`), `sub` (`licenseId`), `exp` (`min(now + leaseTtl, license.ExpiresAt)`), `app`, `key_prefix`, `instance_id`, `max_instances`, `allowed_origins`, `features`, `license_expires_at`, `grace_seconds`.

## 3. Self-Service Request & Approval Portal
- **Public Portal Deep-Link (`rfe.auth.web`):**
  - `https://rfe-auth-web.onrender.com/request-license?appId=sa-gallery&instanceId=<instanceId>&origin=<urlEncodedOrigin>`
  - Optional pre-fill query params: `org`, `email`, or status view (`mode=status&requestId=<guid>&trackingCode=<rfe_req_...>`).
- **Public Request API (Rate-Limited, `[AllowAnonymous]`):**
  - `POST /api/licenses/requests`: Submits `{ appId, requesterName, requesterEmail, organization?, instanceId?, origin?, requestedMaxInstances?, useCaseNotes?, companyWebsite? }` and returns `201` with `requestId` + one-time `rfe_req_...` `trackingCode`. Enforces `409 duplicate_pending_request`, `429 pending_request_limit_exceeded`, and `429 rate_limit_exceeded`.
  - `GET /api/licenses/requests/status?requestId=<guid>&email=<email>|trackingCode=<rfe_req_...>`: Returns current status (`Pending`, `Approved`, `Rejected`), `reviewNotes`, and `issuedKeyPrefix` only (never plaintext `productKey`); returns uniform `404 request_not_found` on mismatch.
- **Admin Review Queue (`AdminOnly` Bearer Token):**
  - `GET /api/licenses/requests`: List requests (`Pending` first, optional `status` & `appId` filters).
  - `POST /api/licenses/requests/{requestId}/approve`: Atomically approves (`SELECT ... FOR UPDATE`), issues a new `rfe_lic_...` Product Key, and optionally emails the requester.
  - `POST /api/licenses/requests/{requestId}/reject`: Atomically rejects with optional `reason` and email notification.

## 4. Client Backend State Machine (`sa-gallery` / future apps)
1. **Never store the Product Key in a browser.** Keep `Licensing:ProductKey` on the client backend only.
2. **Persist a stable `InstanceId`** (env var or client DB/volume — never volatile `Environment.MachineName` in containers).
3. **Startup & Background Refresh:** Call `POST /api/licenses/verify` (e.g. 25–35s timeout for Render cold starts; every 6h) and cache `{ leaseToken, jwksJson }`.
4. **Hard Errors vs. Transient Offline Grace:**
   - On `401`/`403` (`invalid_key`, `license_revoked`, `license_suspended`, `license_expired`, `origin_not_allowed`, `instance_limit_exceeded`): **purge cached lease immediately** and block local login + protected API routes.
   - On `5xx`/network timeout: allow cached lease within `grace_seconds` (default 72h), but **never** past `license_expires_at`.";
            }

            return
@"# RFE Auth & Identity Service — Overview

- **Base URL (Production):** `https://rfe-auth-api.onrender.com`
- **OpenAPI Spec:** `/swagger/v1/swagger.json` | **Scalar UI:** `/scalar/v1` | **Health:** `/health`
- **Capabilities:**
  1. **OAuth 2.1 / OIDC (OpenIddict + PKCE):** `/connect/authorize`, `/connect/token`, `/connect/userinfo`, `/.well-known/openid-configuration`, plus Google (`/api/auth/google/login`) & GitHub (`/api/auth/github/login`).
  2. **User & Application Administration:** `/api/auth/*` (register, login, OTP/email verification, password recovery) and `/api/applications` (`GET` public, `POST`/`DELETE` require `AdminOnly` Bearer token).
  3. **Product Key Licensing & Self-Service Requests (`RfeAuthEnabled = false`):** `/api/licenses/*`, `/api/licenses/requests*`, `/.well-known/license-jwks.json` (ECDSA P-256 `ES256` signed offline leases with instance seats, origin allowlists, revocation, and 72h offline grace), plus the public `/request-license` portal at `https://rfe-auth-web.onrender.com/request-license`.
- Call `get-integration-guide` with `topic: 'oauth-pkce'` or `'product-key-licensing'`, or `search-openapi-operations` to inspect exact endpoints.";
        }

        private class OpenApiOperationDescriptor
        {
            public string Method { get; set; }
            public string Path { get; set; }
            public string OperationId { get; set; }
            public string Summary { get; set; }
            public string Description { get; set; }
            public bool RequiresAuth { get; set; }
            public string[] Tags { get; set; }
        }
    }
}
