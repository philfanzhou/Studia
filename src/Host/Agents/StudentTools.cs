using System.ComponentModel;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Ruoyu.Study.Common.Learning;
using Ruoyu.Study.Student.Database;
using Ruoyu.Study.Student.Service;

namespace Ruoyu.Study.Student.Host.Agents;

internal sealed class StudentTools(StudentDbContext db, ListeningCalendarService listening, TimeProvider clock,
    IServiceProvider services)
{
    private AgentKey Require(string tool, Guid? studentId = null)
    {
        var key = AgentAccess.Current(services);
        if (!AgentAccess.Allows(key, tool) || studentId.HasValue && !key.Students.Contains(studentId.Value))
            throw new McpException("无法访问此学生或工具。");
        return key;
    }

    [McpServerTool(Name = "list_students", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("列出当前授权的学生、姓名和年级。")]
    public async Task<object> List(CancellationToken ct)
    {
        var ids = Require("list_students").Students;
        return new { items = await db.StudentProfiles.Where(s => ids.Contains(s.Id))
            .OrderBy(s => s.Name).ThenBy(s => s.Id).Select(s => new { s.Id, s.Name, s.Grade }).ToListAsync(ct) };
    }

    [McpServerTool(Name = "get_student_context", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("获取学生姓名、年级和授权范围内当前开放的学科编号。")]
    public async Task<object> Context(Guid studentId, CancellationToken ct)
    {
        var subjects = Require("get_student_context", studentId).Subjects;
        var today = LearningDay.Today(clock);
        var profile = await db.StudentProfiles.Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.Name, s.Grade }).SingleOrDefaultAsync(ct) ?? throw new McpException("学生不可用。");
        var openSubjects = await db.StudentOpenSubjects.Where(s => s.StudentId == studentId && subjects.Contains(s.Subject)
            && s.OpenStartDate <= today && (s.OpenEndDate == null || s.OpenEndDate >= today))
            .Select(s => s.Subject).Distinct().OrderBy(x => x).ToArrayAsync(ct);
        return new { profile.Id, profile.Name, profile.Grade, openSubjects };
    }

    [McpServerTool(Name = "get_listening_calendar", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("读取听课文日历和达标情况。month 格式 yyyy-MM，默认北京时间本月。")]
    public async Task<object> Calendar(Guid studentId, CancellationToken ct, string? month = null)
    {
        Require("get_listening_calendar", studentId);
        var today = LearningDay.Today(clock);
        var start = new DateOnly(today.Year, today.Month, 1);
        if (month != null && (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out start) || start.Year is < 1970 or > 9998)) throw new McpException("月份无效。");
        return await listening.CalendarAsync(studentId, start, ct);
    }

    [McpServerTool(Name = "get_listening_day", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("按北京时间日期 yyyy-MM-dd 查询听课文明细，每页 50 条。")]
    public async Task<object> Day(Guid studentId, string date, CancellationToken ct, int page = 1)
    {
        Require("get_listening_day", studentId);
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            || day.Year is < 1970 or > 9998 || page is < 1 or > 100000) throw new McpException("日期或页码无效。");
        return await listening.DetailsAsync(studentId, day, page, 50, ct);
    }
}
