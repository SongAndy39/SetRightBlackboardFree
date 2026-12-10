using System.Diagnostics;
using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Runtime.InteropServices;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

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
var adminSecurity = new AdminSecurity(Path.Combine(dataDirectory, "admin-password.json"));
var noticeStore = new NoticeStore(Path.Combine(dataDirectory, "notices.json"));
var studentStore = new StudentStore(Path.Combine(dataDirectory, "students.json"));
var alarmStore = new AlarmStore(Path.Combine(dataDirectory, "alarms.json"));

app.MapGet("/", () => Results.Content(indexHtml, "text/html; charset=utf-8"));
app.MapGet("/index.html", () => Results.Content(indexHtml, "text/html; charset=utf-8"));
app.MapGet("/app.js", () => Results.Content(appScript, "text/javascript; charset=utf-8"));
app.MapGet("/styles.css", () => Results.Content(styles, "text/css; charset=utf-8"));

app.MapGet("/api/subjects", () => Results.Ok(SubjectData.All));
app.MapGet("/api/auth/status", async (HttpContext context, CancellationToken cancellationToken) =>
    Results.Ok(new
    {
        configured = await adminSecurity.IsConfiguredAsync(cancellationToken),
        authorized = adminSecurity.IsAuthorized(context)
    }));
app.MapPost("/api/auth/setup", async (SetupPasswordRequest request, HttpContext context, CancellationToken cancellationToken) =>
{
    var result = await adminSecurity.SetupAsync(request.Password, context, cancellationToken);
    return result.Success
        ? Results.Ok(new { configured = true, authorized = true })
        : Results.Json(new { message = result.Message }, statusCode: result.StatusCode);
});
app.MapPost("/api/auth/login", async (PasswordRequest request, HttpContext context, CancellationToken cancellationToken) =>
{
    var result = await adminSecurity.LoginAsync(request.Password, context, cancellationToken);
    return result.Success
        ? Results.Ok(new { authorized = true })
        : Results.Json(new { message = result.Message }, statusCode: result.StatusCode);
});
app.MapPost("/api/auth/change-password", async (ChangePasswordRequest request, HttpContext context, CancellationToken cancellationToken) =>
{
    var result = await adminSecurity.ChangePasswordAsync(request.CurrentPassword, request.NewPassword, context, cancellationToken);
    return result.Success
        ? Results.Ok(new { changed = true, authorized = true })
        : Results.Json(new { message = result.Message }, statusCode: result.StatusCode);
}).AddEndpointFilter(AdminAuthorizationFilter.Create(adminSecurity));
app.MapPost("/api/auth/logout", (HttpContext context) =>
{
    adminSecurity.Lock(context);
    return Results.Ok(new { authorized = false });
});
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
}).AddEndpointFilter(AdminAuthorizationFilter.Create(adminSecurity));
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
}).AddEndpointFilter(AdminAuthorizationFilter.Create(adminSecurity));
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
}).AddEndpointFilter(AdminAuthorizationFilter.Create(adminSecurity));
app.MapDelete("/api/students/{name}", async (string name, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(name))
    {
        return Results.BadRequest(new { message = "同学姓名不能为空。" });
    }

    return await studentStore.RemoveAsync(name.Trim(), cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { message = "名单中没有这位同学。" });
}).AddEndpointFilter(AdminAuthorizationFilter.Create(adminSecurity));
app.MapDelete("/api/notices/{id:guid}", async (Guid id, CancellationToken cancellationToken) =>
    await noticeStore.DeleteAsync(id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { message = "这条通知已不存在。" }))
    .AddEndpointFilter(AdminAuthorizationFilter.Create(adminSecurity));
app.MapGet("/api/alarms", async (CancellationToken cancellationToken) =>
    Results.Ok(await alarmStore.GetAllAsync(cancellationToken)));
app.MapPost("/api/alarms", async (AlarmRuleInput request, CancellationToken cancellationToken) =>
{
    if (!DateTime.TryParseExact(request.Time, "HH:mm", null, System.Globalization.DateTimeStyles.None, out _))
    {
        return Results.BadRequest(new { message = "提醒时间格式不正确。" });
    }

    var days = (request.Days ?? []).Distinct().Order().ToArray();
    if (days.Length == 0 || days.Any(day => day is < 0 or > 6))
    {
        return Results.BadRequest(new { message = "请至少选择一个星期。" });
    }

    var rule = new AlarmRule
    {
        Id = Guid.NewGuid().ToString("N"),
        Time = request.Time!,
        Days = [.. days]
    };
    var result = await alarmStore.AddAsync(rule, cancellationToken);
    return result switch
    {
        AlarmAddResult.Added => Results.Created($"/api/alarms/{rule.Id}", rule),
        AlarmAddResult.OverlappingDays => Results.Conflict(new { message = "这个时间点的部分星期已经设置过提醒了。" }),
        _ => Results.Conflict(new { message = "这个提醒已经存在了。" })
    };
});
app.MapDelete("/api/alarms/{id}", async (string id, CancellationToken cancellationToken) =>
    await alarmStore.DeleteAsync(id, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound(new { message = "这个提醒已不存在。" }));
app.MapPost("/api/alarms/preview", async () =>
    await VoiceReminder.SpeakAsync(ReminderScheduler.ReminderText)
        ? Results.Ok(new { playing = true })
        : Results.Json(new { message = "系统语音播报失败，请检查中文语音和声音输出设备。" }, statusCode: 500));
app.MapFallback(() => Results.Content(indexHtml, "text/html; charset=utf-8"));

var reminderScheduler = new ReminderScheduler(alarmStore);
var trayIcon = new TrayIconService();
app.Lifetime.ApplicationStarted.Register(() =>
{
    var addresses = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
        .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses;
    var address = addresses?.FirstOrDefault();
    if (address is null)
    {
        return;
    }

    reminderScheduler.Start(address);
    trayIcon.Start(address, app.Lifetime.StopApplication);
    if (!string.Equals(builder.Configuration["OpenBrowser"], "false", StringComparison.OrdinalIgnoreCase))
    {
        BrowserLauncher.Open(address);
    }
});
app.Lifetime.ApplicationStopped.Register(() =>
{
    reminderScheduler.Dispose();
    trayIcon.Dispose();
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

internal static class BrowserLauncher
{
    public static void Open(string address) =>
        Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
}

internal static class VoiceReminder
{
    // 使用 Windows 系统语音直接输出到声卡，不依赖浏览器是否打开或是否允许自动播放。
    public static Task<bool> SpeakAsync(string text) => Task.Run(() =>
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        object? voice = null;
        try
        {
            var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice")
                ?? throw new InvalidOperationException("系统语音组件不可用。");
            voice = Activator.CreateInstance(voiceType);
            voiceType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, voice, [text]);
            return true;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"语音播报失败：{exception.Message}");
            return false;
        }
        finally
        {
            if (voice is not null && Marshal.IsComObject(voice))
            {
                Marshal.FinalReleaseComObject(voice);
            }
        }
    });
}

internal sealed class TrayIconService : IDisposable
{
    private Thread? _thread;
    private Forms.NotifyIcon? _icon;

    public void Start(string address, Action exit)
    {
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(() => Run(address, exit))
        {
            IsBackground = true,
            Name = "SetRightBlackboardFreeTray"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private void Run(string address, Action exit)
    {
        using var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开通知栏", null, (_, _) => BrowserLauncher.Open(address));
        menu.Items.Add("退出", null, (_, _) =>
        {
            Dispose();
            exit();
        });
        _icon = new Forms.NotifyIcon
        {
            Icon = Drawing.SystemIcons.Information,
            Text = "拾光 · 班级通知栏",
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.MouseClick += (_, eventArgs) =>
        {
            if (eventArgs.Button == Forms.MouseButtons.Left)
            {
                BrowserLauncher.Open(address);
            }
        };
        Forms.Application.Run();
    }

    public void Dispose()
    {
        if (_icon is null)
        {
            return;
        }

        _icon.Visible = false;
        _icon.Dispose();
        _icon = null;
        Forms.Application.ExitThread();
    }
}

internal sealed record AlarmRule
{
    public string Id { get; init; } = "";
    public string Time { get; init; } = "";
    public List<int> Days { get; init; } = [];
}

internal sealed record AlarmRuleInput(string? Time, int[]? Days);

internal enum AlarmAddResult
{
    Added,
    Duplicate,
    OverlappingDays
}

internal sealed class AlarmStore(string filePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IReadOnlyList<AlarmRule>> GetAllAsync(CancellationToken cancellationToken)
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

    public async Task<AlarmAddResult> AddAsync(AlarmRule rule, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rules = await ReadAsync(cancellationToken);
            var sameTimeRules = rules.Where(item => item.Time == rule.Time).ToArray();
            if (sameTimeRules.Any(item => item.Days.Order().SequenceEqual(rule.Days.Order())))
            {
                return AlarmAddResult.Duplicate;
            }

            if (sameTimeRules.Any(item => item.Days.Intersect(rule.Days).Any()))
            {
                return AlarmAddResult.OverlappingDays;
            }

            rules.Add(rule);
            await JsonFile.WriteAllAsync(filePath, rules, JsonOptions, cancellationToken);
            return AlarmAddResult.Added;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var rules = await ReadAsync(cancellationToken);
            var removed = rules.RemoveAll(rule => rule.Id == id) > 0;
            if (removed)
            {
                await JsonFile.WriteAllAsync(filePath, rules, JsonOptions, cancellationToken);
            }

            return removed;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<AlarmRule>> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return [];
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<List<AlarmRule>>(stream, JsonOptions, cancellationToken)
            ?? [];
    }
}

internal sealed class ReminderScheduler(AlarmStore alarmStore) : IDisposable
{
    public const string ReminderText = "请未完成改错的同学尽快完成，完成后尽快找老师。";

    private readonly CancellationTokenSource _cancellation = new();
    private string? _baseAddress;
    private string? _lastTriggeredMinute;

    public void Start(string baseAddress)
    {
        _baseAddress = baseAddress.TrimEnd('/');
        _ = RunAsync(_cancellation.Token);
    }

    public void Dispose()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.Now;
                var minuteKey = now.ToString("yyyy-MM-dd HH:mm");
                var time = now.ToString("HH:mm");
                var rules = await alarmStore.GetAllAsync(cancellationToken);
                var due = rules.Any(rule => rule.Time == time && rule.Days.Contains((int)now.DayOfWeek));
                if (due && minuteKey != _lastTriggeredMinute)
                {
                    _lastTriggeredMinute = minuteKey;
                    Console.WriteLine($"定时提醒已触发：{minuteKey}");
                    _ = VoiceReminder.SpeakAsync(ReminderText);
                    BrowserLauncher.Open($"{_baseAddress}/?reminder={Uri.EscapeDataString(minuteKey)}");
                }

                await Task.Delay(1000, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"定时提醒检查失败：{exception.Message}");
                await Task.Delay(1000, cancellationToken);
            }
        }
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

internal sealed record SetupPasswordRequest(string? Password);

internal sealed record PasswordRequest(string? Password);

internal sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

internal sealed record StudentAddResult(string Name, bool Added);

internal sealed record PasswordRecord(string Salt, string Hash);

internal sealed record PasswordOperationResult(bool Success, int StatusCode, string Message);

internal sealed class AdminSecurity(string filePath)
{
    private const int Iterations = 600_000;
    private const int MinimumPasswordLength = 8;
    private const int MaximumFailedAttempts = 5;
    private const string CookieName = "srbf_admin";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _sessions = new(StringComparer.Ordinal);
    private int _failedAttempts;
    private DateTimeOffset _lockedUntil;

    public bool IsAuthorized(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var token))
        {
            return false;
        }

        if (_sessions.TryGetValue(token, out var expiresAt) && expiresAt > DateTimeOffset.UtcNow)
        {
            return true;
        }

        _sessions.TryRemove(token, out _);
        return false;
    }

    public Task<bool> IsConfiguredAsync(CancellationToken cancellationToken) =>
        Task.FromResult(File.Exists(filePath));

    public async Task<PasswordOperationResult> SetupAsync(
        string? password,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var validation = ValidateNewPassword(password);
        if (validation is not null)
        {
            return new PasswordOperationResult(false, StatusCodes.Status400BadRequest, validation);
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(filePath))
            {
                return new PasswordOperationResult(false, StatusCodes.Status409Conflict, "管理员密码已经设置，请输入密码解锁。");
            }

            await SavePasswordAsync(password!, cancellationToken);
            CreateSession(context);
            return new PasswordOperationResult(true, StatusCodes.Status200OK, "");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PasswordOperationResult> LoginAsync(
        string? password,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_lockedUntil > DateTimeOffset.UtcNow)
            {
                var seconds = (int)Math.Ceiling((_lockedUntil - DateTimeOffset.UtcNow).TotalSeconds);
                return new PasswordOperationResult(false, StatusCodes.Status429TooManyRequests, $"尝试次数过多，请等待 {seconds} 秒后再试。");
            }

            var record = await ReadPasswordAsync(cancellationToken);
            if (record is null)
            {
                return new PasswordOperationResult(false, StatusCodes.Status409Conflict, "管理员密码尚未设置，请先创建密码。");
            }

            if (!VerifyPassword(password, record))
            {
                RegisterFailedAttempt();
                return _lockedUntil > DateTimeOffset.UtcNow
                    ? new PasswordOperationResult(false, StatusCodes.Status429TooManyRequests, "密码错误次数过多，请一分钟后再试。")
                    : new PasswordOperationResult(false, StatusCodes.Status401Unauthorized, "密码不正确，请重试。");
            }

            ResetFailedAttempts();
            CreateSession(context);
            return new PasswordOperationResult(true, StatusCodes.Status200OK, "");
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<PasswordOperationResult> ChangePasswordAsync(
        string? currentPassword,
        string? newPassword,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var validation = ValidateNewPassword(newPassword);
        if (validation is not null)
        {
            return new PasswordOperationResult(false, StatusCodes.Status400BadRequest, validation);
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var record = await ReadPasswordAsync(cancellationToken);
            if (record is null || !VerifyPassword(currentPassword, record))
            {
                return new PasswordOperationResult(false, StatusCodes.Status400BadRequest, "当前密码不正确。");
            }

            await SavePasswordAsync(newPassword!, cancellationToken);
            foreach (var token in _sessions.Keys)
            {
                _sessions.TryRemove(token, out _);
            }

            CreateSession(context);
            return new PasswordOperationResult(true, StatusCodes.Status200OK, "");
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Lock(HttpContext context)
    {
        if (context.Request.Cookies.TryGetValue(CookieName, out var token))
        {
            _sessions.TryRemove(token, out _);
        }

        context.Response.Cookies.Delete(CookieName, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            Path = "/"
        });
    }

    private static string? ValidateNewPassword(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinimumPasswordLength)
        {
            return "密码至少需要 8 个字符。";
        }

        if (password.Length > 128)
        {
            return "密码不能超过 128 个字符。";
        }

        return null;
    }

    private static bool VerifyPassword(string? password, PasswordRecord record)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 128)
        {
            return false;
        }

        var salt = Convert.FromBase64String(record.Salt);
        var expectedHash = Convert.FromBase64String(record.Hash);
        var actualHash = HashPassword(password, salt);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }

    private static byte[] HashPassword(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            32);

    private async Task<PasswordRecord?> ReadPasswordAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(filePath))
        {
            return null;
        }

        await using var stream = File.OpenRead(filePath);
        return await JsonSerializer.DeserializeAsync<PasswordRecord>(stream, JsonOptions, cancellationToken);
    }

    private async Task SavePasswordAsync(string password, CancellationToken cancellationToken)
    {
        var salt = RandomNumberGenerator.GetBytes(32);
        var record = new PasswordRecord(
            Convert.ToBase64String(salt),
            Convert.ToBase64String(HashPassword(password, salt)));
        await JsonFile.WriteAllAsync(filePath, record, JsonOptions, cancellationToken);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private void CreateSession(HttpContext context)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var expiresAt = DateTimeOffset.UtcNow.Add(SessionLifetime);
        _sessions[token] = expiresAt;
        context.Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            IsEssential = true,
            Path = "/",
            Expires = expiresAt
        });
    }

    private void RegisterFailedAttempt()
    {
        _failedAttempts++;
        if (_failedAttempts >= MaximumFailedAttempts)
        {
            _lockedUntil = DateTimeOffset.UtcNow.Add(LockoutDuration);
            _failedAttempts = 0;
        }
    }

    private void ResetFailedAttempts()
    {
        _failedAttempts = 0;
        _lockedUntil = DateTimeOffset.MinValue;
    }
}

internal static class AdminAuthorizationFilter
{
    public static IEndpointFilter Create(AdminSecurity security) => new Filter(security);

    private sealed class Filter(AdminSecurity security) : IEndpointFilter
    {
        public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        {
            if (!security.IsAuthorized(context.HttpContext))
            {
                return Results.Json(
                    new { message = "需要先输入管理员密码，才能修改通知或班级名单。" },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            return await next(context);
        }
    }
}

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
