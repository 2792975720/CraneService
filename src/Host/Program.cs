using CraneService.Application.Monitoring;
using CraneService.Application.Storage;
using CraneService.Infrastructure.Storage;
using CraneService;

Console.Title = "CraneService";

var builder = Host.CreateApplicationBuilder(args);

static void ValidateMainStartupConfiguration(IConfiguration config)
{
    var dbEnabled = bool.TryParse(config["Database:Enabled"], out var enabled) && enabled;
    if (dbEnabled && string.IsNullOrWhiteSpace(config["Database:ConnectionString"]))
    {
        throw new InvalidOperationException("Database:ConnectionString is required when Database:Enabled=true.");
    }

    var authEnabled = bool.TryParse(config["Auth:Enabled"], out var aEnabled) && aEnabled;
    if (authEnabled && string.IsNullOrWhiteSpace(config["Auth:SecretValueEncryptionKey"]))
    {
        throw new InvalidOperationException("Auth:SecretValueEncryptionKey is required when Auth:Enabled=true.");
    }
}

ValidateMainStartupConfiguration(builder.Configuration);

// 绑定 TcpServer 配置
builder.Services.Configure<TcpServerOptions>(builder.Configuration.GetSection("TcpServer"));
// 绑定存储与采样周期配置
builder.Services.Configure<StorageOptions>(builder.Configuration.GetSection("Storage"));
// 绑定协议配置
builder.Services.Configure<ProtocolOptions>(builder.Configuration.GetSection("Protocol"));
// 报警阈值配置
builder.Services.Configure<AlarmOptions>(builder.Configuration.GetSection("Alarm"));
// 数据库配置
builder.Services.Configure<DatabaseOptions>(builder.Configuration.GetSection("Database"));
// 国标必选项校验配置
builder.Services.Configure<ComplianceOptions>(builder.Configuration.GetSection("Compliance"));
// 设备鉴权配置
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
// TLS 配置
builder.Services.Configure<TlsOptions>(builder.Configuration.GetSection("Tls"));

// 日志（控制台 + 默认）
builder.Logging.AddConsole();

// 注册数据存储：文件 + 可选数据库，通过 CompositeDataStore 聚合
builder.Services.AddSingleton<FileDataStore>();
builder.Services.AddSingleton<DbDataStore>();
builder.Services.AddSingleton<IDeviceStateReader>(sp => sp.GetRequiredService<DbDataStore>());
builder.Services.AddSingleton<CraneService.Services.IOutboxDispatcher>(sp => sp.GetRequiredService<DbDataStore>());
builder.Services.AddSingleton<IDataStore>(sp =>
{
    var fileStore = sp.GetRequiredService<FileDataStore>();
    var dbStore = sp.GetRequiredService<DbDataStore>();
    var logger = sp.GetRequiredService<ILogger<CompositeDataStore>>();
    return new CompositeDataStore(logger, fileStore, dbStore);
});

// 注册业务服务、TcpServer、Worker
builder.Services.AddSingleton<IDeviceDataService, DeviceDataService>();
builder.Services.AddSingleton<IProtocolErrorStatsCollector, ProtocolErrorStatsCollector>();
builder.Services.AddSingleton<IAlarmRepository, DbAlarmRepository>();
builder.Services.AddSingleton<IAlarmService, AlarmService>();
builder.Services.AddSingleton<IComplianceService, ComplianceService>();
builder.Services.AddSingleton<CraneService.Services.IDeviceSecretProvider, CraneService.Services.DeviceSecretProvider>();
builder.Services.AddHostedService(sp => (CraneService.Services.DeviceSecretProvider)sp.GetRequiredService<CraneService.Services.IDeviceSecretProvider>());
builder.Services.AddSingleton<TcpServer>();
builder.Services.AddHostedService<Worker>();
builder.Services.AddHostedService<CraneService.Services.RetentionCleanupService>();
builder.Services.AddHostedService<CraneService.Services.ProtocolErrorStatsFlushService>();
builder.Services.AddHostedService<CraneService.Services.ComplianceCoverageFlushService>();
builder.Services.AddHostedService<CraneService.Services.OutboxDispatchService>();

var host = builder.Build();
host.Run();
