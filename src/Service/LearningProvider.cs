using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Ruoyu.Study.Student.Service;

internal sealed class LearningProviderUnavailableException : Exception;

/// <summary>Only the learning key and the durable handoff generation leave the Student boundary.</summary>
internal sealed class LearningProvider(IHttpClientFactory clients, IConfiguration config)
{
    private const int RequestTimeoutMinutes = 6;
    private const string ApiBasePath = "/learning/v1/";
    private const string StoreHeaderName = "X-Learning-Store";
    private const string GenerationHeaderName = "X-Learning-Generation";

    internal static void Register(IServiceCollection services, string? connection)
    {
        services.AddSingleton(new LearningRoutingDatabase(connection ?? throw new InvalidOperationException("Student database connection is required.")));
        services.AddSingleton<LearningProvider>();
        services.AddHttpClient(nameof(LearningProvider), client => client.Timeout = TimeSpan.FromMinutes(RequestTimeoutMinutes))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
    }

    internal async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content,
        LearningDestination destination, CancellationToken ct)
    {
        var url = config["Lexarbor:BaseUrl"]?.TrimEnd('/') ?? "";
        var key = config["Lexarbor:Learning:ApiKey"] ?? "";
        if (!LexarborApiKey.IsValid(key) || !LexarborApiKey.IsAllowedEndpoint(url, config.GetValue<bool>("Lexarbor:AllowInsecureHttp")))
            throw new LearningProviderUnavailableException();
        using var request = new HttpRequestMessage(method, url + ApiBasePath + path);
        request.Content = content;
        request.Headers.Add(LexarborApiKey.HeaderName, key);
        request.Headers.Add(StoreHeaderName, destination.StoreId.ToString());
        if (destination.Generation is Guid generation)
            request.Headers.Add(GenerationHeaderName, generation.ToString());
        var response = await clients.CreateClient(nameof(LearningProvider)).SendAsync(request, ct);
        if (!response.Headers.TryGetValues(StoreHeaderName, out var stores)
            || !Guid.TryParse(stores.SingleOrDefault(), out var store) || store != destination.StoreId
            || response.StatusCode == HttpStatusCode.Conflict && response.Content.Headers.ContentType is null)
        {
            response.Dispose();
            throw new LearningProviderUnavailableException();
        }
        return response;
    }

    internal async Task ForwardAsync(HttpContext context, LearningDestination destination, HttpContent? content = null)
    {
        var req = context.Request;
        if (content is null && (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody
            ?? (req.ContentLength > 0 || req.Headers.ContainsKey("Transfer-Encoding"))))
        {
            // Student owns the request stream. This HttpContent copies it without taking ownership.
            content = new RequestContent(req.Body, req.ContentLength);
            if (req.ContentType is not null) content.Headers.TryAddWithoutValidation("Content-Type", req.ContentType);
        }
        using var response = await SendAsync(new HttpMethod(req.Method),
            req.Path.ToUriComponent().TrimStart('/') + req.QueryString.ToUriComponent(), content, destination, context.RequestAborted);
        context.Response.StatusCode = (int)response.StatusCode;
        context.Response.ContentType = response.Content.Headers.ContentType?.ToString();
        context.Response.Headers.CacheControl = "no-store";
        await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }

    private sealed class RequestContent(Stream source, long? length) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => source.CopyToAsync(stream);
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) =>
            source.CopyToAsync(stream, ct);
        protected override bool TryComputeLength(out long size) { size = length ?? 0; return length.HasValue; }
    }
}

internal sealed record LearningDestination(Guid StoreId, Guid? Generation);
internal sealed class LearningRoutingDatabase(string connection)
{
    private const long RoutingLockKey = 72786553492055144;

    internal NpgsqlConnection Open() => new(new NpgsqlConnectionStringBuilder(connection)
        { ApplicationName = "Student learning request gate" }.ConnectionString);

    internal static async Task<LearningDestination?> AcquireAsync(NpgsqlConnection gate, CancellationToken ct)
    {
        await using var acquire = new NpgsqlCommand($"SELECT pg_advisory_xact_lock_shared({RoutingLockKey})", gate);
        await acquire.ExecuteNonQueryAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT store_id, generation FROM learning_destination WHERE enroll_new AND pending_operation IS NULL
            """, gate);
        await using var rows = await command.ExecuteReaderAsync(ct);
        return await rows.ReadAsync(ct) ? new(rows.GetGuid(0), rows.IsDBNull(1) ? null : rows.GetGuid(1)) : null;
    }

    // A migrated installation retains its existing binding. New installations explicitly pin
    // the UUID returned by the learning key's /storage endpoint before provisioning learners.
    internal async Task BindAsync(string? setting)
    {
        await using var db = Open();
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        await using var gate = new NpgsqlCommand($"""
            SELECT pg_advisory_xact_lock({RoutingLockKey});
            LOCK TABLE student_profile IN SHARE ROW EXCLUSIVE MODE
            """, db);
        await gate.ExecuteNonQueryAsync();
        await using var current = new NpgsqlCommand("SELECT store_id FROM learning_destination", db);
        var bound = await current.ExecuteScalarAsync() as Guid?;
        if (!string.IsNullOrWhiteSpace(setting))
        {
            if (!Guid.TryParse(setting, out var store) || store == Guid.Empty || (bound.HasValue && bound != store))
                throw new InvalidOperationException("Lexarbor:Learning:StoreId is invalid or conflicts with the current binding.");
            if (bound is null)
            {
                await using var bind = new NpgsqlCommand("""
                    INSERT INTO learning_destination(singleton,store_id,enroll_new) VALUES (true,$1,true)
                    """, db);
                bind.Parameters.AddWithValue(store);
                await bind.ExecuteNonQueryAsync();
                await using var profiles = new NpgsqlCommand("INSERT INTO learning_student_route(student_id,remote,provision) SELECT id,true,true FROM student_profile", db);
                await profiles.ExecuteNonQueryAsync();
            }
        }
        await tx.CommitAsync();
    }
}
