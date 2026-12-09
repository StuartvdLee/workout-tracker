var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddHttpClient("api", client =>
{
    client.BaseAddress = new Uri("https+http://api");
});
#pragma warning disable EXTEXP0001 // Goal events and one-use continuations must not be retried by the proxy.
builder.Services.AddHttpClient("weekly-goals-api", client =>
{
    client.BaseAddress = new Uri("https+http://api");
}).RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001

var app = builder.Build();

app.MapDefaultEndpoints();

app.MapGet("/api/workout-goals/weekly", async (HttpRequest request, IHttpClientFactory factory, ILogger<Program> logger) =>
{
    try
    {
        var response = await factory.CreateClient("weekly-goals-api").GetAsync($"/api/workout-goals/weekly{request.QueryString}", request.HttpContext.RequestAborted);
        return Results.Content(await response.Content.ReadAsStringAsync(request.HttpContext.RequestAborted), "application/json", statusCode: (int)response.StatusCode);
    }
    catch (HttpRequestException ex)
    {
        WebProxyLog.ProxyError(logger, "GET /api/workout-goals/weekly", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPut("/api/workout-goals/weekly", async (HttpRequest request, IHttpClientFactory factory, ILogger<Program> logger) =>
{
    const long maxRequestBytes = 4096;
    if (request.ContentLength > maxRequestBytes)
        return Results.Json(new { error = "Goal request is too large." }, statusCode: 413);
    var sizeFeature = request.HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = maxRequestBytes;
    try
    {
        var buffer = new byte[maxRequestBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length &&
               (read = await request.Body.ReadAsync(buffer.AsMemory(length), request.HttpContext.RequestAborted)) > 0)
            length += read;
        if (length > maxRequestBytes)
            return Results.Json(new { error = "Goal request is too large." }, statusCode: 413);
        using var content = new ByteArrayContent(buffer, 0, length);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        var response = await factory.CreateClient("weekly-goals-api").PutAsync("/api/workout-goals/weekly", content, request.HttpContext.RequestAborted);
        return Results.Content(await response.Content.ReadAsStringAsync(request.HttpContext.RequestAborted), "application/json", statusCode: (int)response.StatusCode);
    }
    catch (BadHttpRequestException ex) when (ex.StatusCode == 413)
    {
        return Results.Json(new { error = "Goal request is too large." }, statusCode: 413);
    }
    catch (HttpRequestException ex)
    {
        WebProxyLog.ProxyError(logger, "PUT /api/workout-goals/weekly", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/workout-types", async (IHttpClientFactory httpClientFactory) =>
{
    var client = httpClientFactory.CreateClient("api");
    var response = await client.GetAsync("/api/workout-types");
    response.EnsureSuccessStatusCode();
    var content = await response.Content.ReadAsStringAsync();
    return Results.Content(content, "application/json");
});

app.MapGet("/api/muscles", async (ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync("/api/muscles");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "GET /api/muscles", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/exercises", async (ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync("/api/exercises");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "GET /api/exercises", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPost("/api/exercises", async (ILogger<Program> logger, HttpRequest request, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/exercises", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "POST /api/exercises", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPost("/api/muscles", async (ILogger<Program> logger, HttpRequest request, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/muscles", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "POST /api/muscles", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPatch("/api/muscles/{muscleId:guid}", async (Guid muscleId, ILogger<Program> logger, HttpRequest request, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PatchAsync($"/api/muscles/{muscleId}", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"PATCH /api/muscles/{muscleId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapDelete("/api/muscles/{muscleId:guid}", async (Guid muscleId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.DeleteAsync($"/api/muscles/{muscleId}");
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
            return Results.NoContent();
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"DELETE /api/muscles/{muscleId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPut("/api/exercises/{exerciseId:guid}", async (Guid exerciseId, ILogger<Program> logger, HttpRequest request, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PutAsync($"/api/exercises/{exerciseId}", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"PUT /api/exercises/{exerciseId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapDelete("/api/exercises/{exerciseId:guid}", async (Guid exerciseId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.DeleteAsync($"/api/exercises/{exerciseId}");
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return Results.NoContent();
        }
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"DELETE /api/exercises/{exerciseId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/workouts", async (ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync("/api/workouts");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "GET /api/workouts", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/workouts/{workoutId:guid}", async (Guid workoutId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync($"/api/workouts/{workoutId}");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"GET /api/workouts/{workoutId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/workouts/{workoutId:guid}/previous-performance", async (Guid workoutId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync($"/api/workouts/{workoutId}/previous-performance");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"GET /api/workouts/{workoutId}/previous-performance", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/workouts/{workoutId:guid}/session-trends", async (Guid workoutId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync($"/api/workouts/{workoutId}/session-trends");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"GET /api/workouts/{workoutId}/session-trends", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPost("/api/workouts", async (ILogger<Program> logger, HttpRequest request, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/workouts", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "POST /api/workouts", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPut("/api/workouts/{workoutId:guid}", async (Guid workoutId, ILogger<Program> logger, HttpRequest request, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PutAsync($"/api/workouts/{workoutId}", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"PUT /api/workouts/{workoutId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapDelete("/api/workouts/{workoutId:guid}", async (Guid workoutId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.DeleteAsync($"/api/workouts/{workoutId}");
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return Results.NoContent();
        }
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"DELETE /api/workouts/{workoutId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPost("/api/workouts/{workoutId:guid}/sessions", async (Guid workoutId, ILogger<Program> logger, HttpContext context, IHttpClientFactory httpClientFactory) =>
{
    const long maxRequestBytes = 1_048_576;
    var request = context.Request;
    if (request.ContentLength > maxRequestBytes)
        return Results.Json(new { error = "Workout completion request is too large." }, statusCode: 413);
    var sizeFeature = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
    if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = maxRequestBytes;
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PostAsync($"/api/workouts/{workoutId}/sessions", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (BadHttpRequestException ex) when (ex.StatusCode == 413)
    {
        return Results.Json(new { error = "Workout completion request is too large." }, statusCode: 413);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"POST /api/workouts/{workoutId}/sessions", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/sessions", async (ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync("/api/sessions");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "GET /api/sessions", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/statistics/workouts", async (
    HttpRequest request,
    ILogger<Program> logger,
    IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync($"/api/statistics/workouts{request.QueryString}");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "GET /api/statistics/workouts", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/sessions/latest", async (ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync("/api/sessions/latest");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, "GET /api/sessions/latest", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapGet("/api/sessions/{sessionId:guid}", async (Guid sessionId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.GetAsync($"/api/sessions/{sessionId}");
        var content = await response.Content.ReadAsStringAsync();
        return Results.Content(content, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"GET /api/sessions/{sessionId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapPut("/api/sessions/{sessionId:guid}", async (Guid sessionId, ILogger<Program> logger, HttpRequest request, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var body = await new StreamReader(request.Body).ReadToEndAsync();
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var response = await client.PutAsync($"/api/sessions/{sessionId}", content);
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"PUT /api/sessions/{sessionId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.MapDelete("/api/sessions/{sessionId:guid}", async (Guid sessionId, ILogger<Program> logger, IHttpClientFactory httpClientFactory) =>
{
    try
    {
        var client = httpClientFactory.CreateClient("api");
        var response = await client.DeleteAsync($"/api/sessions/{sessionId}");
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return Results.NoContent();
        }
        var responseContent = await response.Content.ReadAsStringAsync();
        return Results.Content(responseContent, "application/json", statusCode: (int)response.StatusCode);
    }
    catch (Exception ex)
    {
        WebProxyLog.ProxyError(logger, $"DELETE /api/sessions/{sessionId}", ex);
        return Results.Json(new { error = "API unavailable." }, statusCode: 502);
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapFallbackToFile("index.html");

app.Run();
// Expose Program class for WebApplicationFactory in tests
public partial class Program { }

internal static partial class WebProxyLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "Error proxying {Route}")]
    public static partial void ProxyError(ILogger logger, string route, Exception ex);
}
