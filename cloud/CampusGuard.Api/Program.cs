using System.Text.Json;
using CampusGuard.Api.Data;
using CampusGuard.Api.Hubs;
using CampusGuard.Api.Options;
using CampusGuard.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSignalR().AddJsonProtocol(o =>
{
    // 推送负载统一 camelCase，前端 TS 直接对齐
    o.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});
builder.Services.Configure<CampusGuardOptions>(builder.Configuration.GetSection(CampusGuardOptions.SectionName));
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=campusguard.db"));
builder.Services.AddScoped<EventIngestService>();
builder.Services.AddScoped<NodeConfigService>();
builder.Services.AddSingleton<RealtimeNotifier>();
builder.Services.AddSingleton<NodeStatusMonitor>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<NodeStatusMonitor>());
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.SetIsOriginAllowed(_ => true).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

app.UseCors();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// 事件快照目录：wwwroot/uploads/events
// 显式用 PhysicalFileProvider 挂载 /uploads，避免 wwwroot 启动时不存在导致 WebRootFileProvider 为 Null 的问题
var uploadsRoot = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads");
Directory.CreateDirectory(Path.Combine(uploadsRoot, "events"));
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsRoot),
    RequestPath = "/uploads",
});

// 开发阶段不照顾迁移：按当前实体模型直接建库（调整表结构后删除 campusguard.db 重建即可）
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
}

app.MapControllers();
app.MapHub<AlertsHub>("/hubs/alerts");

app.MapGet("/health", () => Results.Json(new
{
    status = "ok",
    service = "campus-guard-cloud",
    time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
}));

app.Run();
