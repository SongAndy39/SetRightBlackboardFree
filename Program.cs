using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
// 默认会向 Windows 事件日志写日志，普通权限下会被拒绝，进而把真正的错误掩盖掉。
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options => options.SingleLine = false);
if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
{
    builder.WebHost.UseUrls("http://127.0.0.1:5089");
}

var app = builder.Build();
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/json; charset=utf-8";
    await context.Response.WriteAsJsonAsync(new
    {
        message = "数据保存失败：数据文件可能被占用或被安全软件拦截，请稍后重试。"
    });
}));
var assembly = typeof(SubjectData).Assembly;
var indexHtml = ReadEmbeddedText(assembly, "SetRightBlackboardFree.index.html");
var appScript = ReadEmbeddedText(assembly, "SetRightBlackboardFree.app.js");
var styles = ReadEmbeddedText(assembly, "SetRightBlackboardFree.styles.css");
var dataDirectory = ResolveDataDirectory();
var noticeStore = new NoticeStore(Path.Combine(dataDirectory, "notices.json"));
var studentStore = new StudentStore(Path.Combine(dataDirectory, "students.json"));

app.MapGet("/", () => Results.Content(indexHtml, "text/html; charset=utf-8"));
app.MapGet("/index.html", () => Results.Content(indexHtml, "text/html; charset=utf-8"));
app.MapGet("/app.js", () => Results.Content(appScript, "text/javascript; charset=utf-8"));
app.MapGet("/styles.css", () => Results.Content(styles, "text/css; charset=utf-8"));

app.MapGet("/api/subjects", () => Results.Ok(SubjectData.All));
app.MapGet("/api/students", async (CancellationToken cancellationToken) =>
    Results.Ok(await studentStore.GetAllAsync(cancellationToken)));
app.MapPost("/api/students", async (CreateStudentRequest request, CancellationToken cancellationToken) =>
{
    var name = request.Name?.Trim();
    if (string.IsNullOrWhiteSpace(name) || name.Length > 40)
    {
        return Results.BadRequest(new { message = "同学姓名不能为空且不能超过 40 个字符。" });
    }

    var result = await studentStore.AddAsync(name, cancellationToken);
    return Results.Ok(new { name = result.Name, added = result.Added });
});
app.MapGet("/api/notices", async (string? subject, CancellationToken cancellationToken) =>
{
    var notices = await noticeStore.GetAllAsync(cancellationToken);
    return Results.Ok(string.IsNullOrWhiteSpace(subject)
        ? notices
        : notices.Where(notice => notice.SubjectId == subject).ToArray());
});
app.MapPost("/api/notices", async (CreateNoticeRequest request, CancellationToken cancellationToken) =>
{
    var subjectId = request.SubjectId;
    if (subjectId is null || !SubjectData.All.Any(subject => subject.Id == subjectId))
    {
        return Results.BadRequest(new { message = "请选择有效的学科。" });
    }

    var kind = string.IsNullOrWhiteSpace(request.Kind) ? NoticeKinds.Correct : request.Kind.Trim();
    if (!NoticeKinds.All.Contains(kind))
    {
        return Results.BadRequest(new { message = "任务类型不正确。" });
    }

    var names = (request.StudentNames ?? [])
        .Select(name => name?.Trim())
        .Where(name => !string.IsNullOrWhiteSpace(name))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();
    if (names.Length == 0)
    {
        return Results.BadRequest(new { message = "请至少选择一位同学。" });
    }

    if (names.Any(name => name!.Length > 40))
    {
        return Results.BadRequest(new { message = "同学姓名不能超过 40 个字符。" });
    }

    var content = request.Content?.Trim();
    if (content is { Length: > 1000 })
    {
        return Results.BadRequest(new { message = "通知内容不能超过 1000 个字符。" });
    }

    if (string.IsNullOrWhiteSpace(content))
    {
        content = null;
    }

    var savedNames = new List<string>();
    foreach (var name in names)
    {
        var saved = await studentStore.AddAsync(name!, cancellationToken);
        savedNames.Add(saved.Name);
    }

    var notice = new Notice
    {
        Id = Guid.NewGuid(),
        SubjectId = subjectId,
        Kind = kind,
        Students = savedNames,
        Content = content,
        CreatedAt = DateTimeOffset.UtcNow
    };
    await noticeStore.AddAsync(notice, cancellationToken);
    return Results.Created($"/api/notices/{notice.Id}", notice);
});
app.MapDelete("/api/notices/{id:guid}/students/{name}", async (Guid id, string name, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.BadRequest(new { message = "同学姓名不能为空。" });
    }

    var result = await noticeStore.RemoveStudentAsync(id, name.Trim(), cancellationToken);
    return result == NoticeUpdateResult.NotFound
        ? Results.NotFound(new { message = "这条通知已不存在。" })
        : Results.NoContent();
});
app.MapDelete("/api/students/{name}", async (string name, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.BadRequest(new { message = "同学姓名不能为空。" });
    }

    return await studentStore.RemoveAsync(name.Trim(), cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { message = "名单中没有这位同学。" });
});
app.MapDelete("/api/notices/{id:guid}", async (Guid id, CancellationToken cancellationToken) =>
    await noticeStore.DeleteAsync(id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { message = "这条通知已不存在。" }));
app.MapFallback(() => Results.Content(indexHtml, "text/html; charset=utf-8"));

app.Lifetime.ApplicationStarted.Register(() =>
{
    if (string.Equals(builder.Configuration["OpenBrowser"], "false", StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    var addresses = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
        .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses;
    var address = addresses?.FirstOrDefault();
    if (address is not null)
    {
        Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
    }
});

app.Run();

static string ReadEmbeddedText(Assembly assembly, string resourceName)
{
    using var stream = assembly.GetManifestResourceStream(resourceName)
        ?? throw new InvalidOperationException($"Embedded web asset '{resourceName}' was not found.");
    using var reader = new StreamReader(stream, Encoding.UTF8);
    return reader.ReadToEnd();
}

static string ResolveDataDirectory()
{
    var configured = Environment.GetEnvironmentVariable("SETRIGHT_DATA_DIR");
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return configured;
    }

    var preferred = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SetRightBlackboardFree");
    // 部分安全软件会拦截应用写用户目录，此时退回到程序所在目录，保证功能可用。
    return CanWrite(Path.Combine(preferred, ".write-test"))
        ? preferred
        : Path.Combine(AppContext.BaseDirectory, "data");
}

static bool CanWrite(string probePath)
{
    try
    {
        Directory.CreateDirectory(Path.GetDirectoryName(probePath)!);
        File.WriteAllText(probePath, "ok");
        File.Delete(probePath);
        return true;
    }
    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
    {
        return false;
    }
}

internal sealed record Subject(string Id, string Name, string ShortName, string Color, string Background);

internal static class NoticeKinds
{
    public const string Correct = "改错";
    public const string Office = "去老师办公室";

    public static readonly IReadOnlyList<string> All = [Correct, Office];
}

internal sealed record Notice
{
    public Guid Id { get; init; }

    public string SubjectId { get; init; } = "";

    public string Kind { get; init; } = NoticeKinds.Correct;

    public List<string> Students { get; init; } = [];

    // 兼容旧版本数据文件里的单个 studentName 字段。
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StudentName { get; init; }

    public string? Content { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

internal sealed record CreateNoticeRequest(
    string? SubjectId,
    string[]? StudentNames,
    string? Kind,
    string? Content);

internal sealed record CreateStudentRequest(string? Name);

internal sealed record StudentAddResult(string Name, bool Added);

internal enum NoticeUpdateResult
{
    NotFound,
    Updated,
    Deleted
}

internal sealed class StudentStore(string filePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<string>> GetAllAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ReadAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<StudentAddResult> AddAsync(string name, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var students = await ReadAsync(cancellationToken);
            var existing = students.FirstOrDefault(student =>
                string.Equals(student, name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                return new StudentAddResult(existing, false);
            }

            students.Add(name);
            await WriteAsync(students, cancellationToken);
            return new StudentAddResult(name, true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> RemoveAsync(string name, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var students = await ReadAsync(cancellationToken);
            var removed = students.RemoveAll(student =>
                string.Equals(student, name, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                await WriteAsync(students, cancellationToken);
            }

            return removed;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<string>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return [.. StudentData.DefaultNames];
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<List<string>>(stream, JsonOptions, cancellationToken)
            ?? [];
    }

    private async Task WriteAsync(List<string> students, CancellationToken cancellationToken)
    {
        await JsonFile.WriteAllAsync(filePath, students, JsonOptions, cancellationToken);
    }
}

internal sealed class NoticeStore(string filePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<Notice>> GetAllAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var notices = await ReadAsync(cancellationToken);
            return notices.OrderByDescending(notice => notice.CreatedAt).ToArray();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task AddAsync(Notice notice, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var notices = await ReadAsync(cancellationToken);
            notices.Add(notice);
            await WriteAsync(notices, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var notices = await ReadAsync(cancellationToken);
            var removed = notices.RemoveAll(notice => notice.Id == id) > 0;
            if (removed)
            {
                await WriteAsync(notices, cancellationToken);
            }

            return removed;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NoticeUpdateResult> RemoveStudentAsync(Guid id, string name, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var notices = await ReadAsync(cancellationToken);
            var index = notices.FindIndex(notice => notice.Id == id);
            if (index < 0)
            {
                return NoticeUpdateResult.NotFound;
            }

            var notice = notices[index];
            var remaining = notice.Students
                .Where(student => !string.Equals(student, name, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (remaining.Count == 0)
            {
                notices.RemoveAt(index);
                await WriteAsync(notices, cancellationToken);
                return NoticeUpdateResult.Deleted;
            }

            notices[index] = notice with { Students = remaining };
            await WriteAsync(notices, cancellationToken);
            return NoticeUpdateResult.Updated;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<Notice>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        await using var stream = File.OpenRead(filePath);
        var notices = await JsonSerializer.DeserializeAsync<List<Notice>>(stream, JsonOptions, cancellationToken)
            ?? [];
        foreach (var notice in notices)
        {
            // 旧数据只有单个 studentName，读取时合并到新字段，避免历史通知丢失。
            if (notice.Students.Count == 0 && !string.IsNullOrWhiteSpace(notice.StudentName))
            {
                notice.Students.Add(notice.StudentName.Trim());
            }
        }

        return notices;
    }

    private async Task WriteAsync(List<Notice> notices, CancellationToken cancellationToken)
    {
        await JsonFile.WriteAllAsync(filePath, notices, JsonOptions, cancellationToken);
    }
}

internal static class JsonFile
{
    // 先写临时文件再替换，遇到杀毒软件/索引器的瞬时占用时自动重试。
    public static async Task WriteAllAsync<T>(string path, T value, JsonSerializerOptions options, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, options);
        var tempPath = path + ".tmp";
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken);
                File.Move(tempPath, path, true);
                return;
            }
            catch (Exception exception) when ((exception is IOException or UnauthorizedAccessException) && attempt < 4)
            {
                await Task.Delay(80 * (attempt + 1), cancellationToken);
            }
        }
    }
}

internal static class StudentData
{
    public static readonly IReadOnlyList<string> DefaultNames =
    [
        "车昕妤", "陈浩元", "陈幸武", "陈炫如", "陈一畅", "陈一嘉", "戴泽睿", "丁鹏雲", "范子墨",
        "傅泓凯", "高傲", "郭储源", "何珺涵", "黄佩霖", "金晨旭", "孔卿云", "李晨溪", "李锦瑞",
        "李俊翔", "李昕林", "刘浩然", "刘宇航", "陆悠然", "陆泽畅", "马伊茗", "马裕荃", "帕哈尔丁",
        "祁毓涵", "秦永耀", "宋宝毅", "孙景铄", "孙敏皓", "谭蔺轩", "谭雅雯", "唐贤齐", "汪孝谦",
        "王珺瑶", "王妙涵", "王若豪", "王薇薇", "王薇伊", "王梓辉", "吴雨彤", "吴政润", "武嘉琦",
        "杨博瑞", "杨可欣", "杨宇泽", "叶子铭", "张瑾琪", "张诗涵", "张天逸", "张鑫锐", "张雅琦",
        "张云禅", "赵彦博", "周彦晟", "周正轩", "朱俍宇", "朱麒羽", "刘宸旭", "李雅琪", "唐艺宸",
        "陈籽翔", "宫晟程", "刘子涵", "李韪译"
    ];
}

internal static class SubjectData
{
    public static readonly IReadOnlyList<Subject> All =
    [
        new("chinese", "语文", "语", "#e7795b", "#fff0e9"),
        new("math", "数学", "数", "#5479dd", "#edf2ff"),
        new("english", "英语", "英", "#45a985", "#eaf7f0"),
        new("physics", "物理", "物", "#efaa45", "#fff4df"),
        new("chemistry", "化学", "化", "#38a9b5", "#e7f7f8"),
        new("politics", "政治", "政", "#8b70cf", "#f2edfc"),
        new("history", "历史", "史", "#d56c86", "#fcecf0")
    ];
}
