using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Ruoyu.Study.Common.Oss;

namespace Ruoyu.Study.Student.Service;

public static partial class OssHttpEndpoints
{
    private static Task<IResult> RepracticePage(Guid homework, Guid student, Guid part, HttpContext http,
        IConfiguration configuration, IOssService storage)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        var key = configuration["Repractice:WorkerKey"];
        var auth = http.Request.Headers.Authorization;
        if (key is not { Length: >= 32 } || auth.Count != 1 || auth.ToString().Length > 4096 ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes($"Bearer {key}")),
                SHA256.HashData(Encoding.UTF8.GetBytes(auth.ToString()))))
            return Task.FromResult(Results.Unauthorized());
        if (homework == Guid.Empty || student == Guid.Empty || part == Guid.Empty)
            return Task.FromResult(Results.BadRequest());
        return GetHomeworkImageContent($"uploads/homework/{homework:D}/{student:D}/{part:N}.jpg", storage, http);
    }
}
