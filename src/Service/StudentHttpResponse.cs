using System.Net;
using Microsoft.AspNetCore.Http;

namespace Ruoyu.Study.Student.Service;

/// <summary>
/// 统一 HTTP 响应信封 helper。
/// 所有 StudentHttpEndpoints / ImageUploadHttpEndpoints / OssHttpEndpoints 的返回必须走此 helper。
/// 响应格式：
///   成功：{ "success": true, "data": ... } / { "success": true }
///   失败：{ "success": false, "message": "..." }
/// </summary>
public static class StudentHttpResponse
{
    /// <summary>
    /// 成功响应：{ "success": true, "data": ... }
    /// </summary>
    public static IResult Ok<T>(T data) => Results.Ok(new { success = true, data });

    /// <summary>
    /// 成功响应（无 data，仅 success=true）。
    /// </summary>
    public static IResult Ok() => Results.Ok(new { success = true });

    /// <summary>
    /// 400 Bad Request：{ "success": false, "message": "..." }
    /// </summary>
    public static IResult BadRequest(string message)
        => Results.BadRequest(new { success = false, message });

    /// <summary>
    /// 404 Not Found：{ "success": false, "message": "..." }
    /// </summary>
    public static IResult NotFound(string message)
        => Results.NotFound(new { success = false, message });

    /// <summary>
    /// 409 Conflict：{ "success": false, "message": "..." }
    /// </summary>
    public static IResult Conflict(string message)
        => Results.Json(new { success = false, message }, statusCode: (int)HttpStatusCode.Conflict);

    /// <summary>
    /// 500 Internal Server Error：{ "success": false, "message": "..." }
    /// </summary>
    public static IResult Internal(string message)
        => Results.Json(new { success = false, message }, statusCode: (int)HttpStatusCode.InternalServerError);
}
