namespace SinavSistemi.Web.Services;

// Node examBackup.js'teki iki mekanizmayi tasir:
//   1) Gun basi fallback: o gun icin yedek dosyasi yoksa startup'ta/ilk tick'te uretir.
//   2) Zamanli: her gun yerel saat 09:00 ve 18:00'de bir kez tetikler. Dakikada bir
//      kontrol eder; server o saati gecince baslarsa (orn 10:00) ayni gun icindeyse yakalar.
public class ScheduledBackupService : BackgroundService
{
    private static readonly int[] ScheduledHours = { 9, 18 };

    private readonly ExamBackupService _backup;
    private readonly ILogger<ScheduledBackupService> _logger;
    private readonly Dictionary<int, string?> _lastScheduledRun = new() { [9] = null, [18] = null };

    public ScheduledBackupService(ExamBackupService backup, ILogger<ScheduledBackupService> logger)
    {
        _backup = backup;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Startup fallback: bugun icin yedek yoksa hemen uret
        try
        {
            if (!File.Exists(_backup.DailyPath()))
            {
                var count = await _backup.GenerateBackupAsync(stoppingToken);
                _logger.LogInformation("[backup] startup gun-basi: {Count} sinav yazildi", count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[backup] startup gun-basi hatasi");
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = DateTime.Now;
                var today = now.ToString("yyyy-MM-dd");
                foreach (var target in ScheduledHours)
                {
                    if (now.Hour >= target && _lastScheduledRun[target] != today)
                    {
                        _lastScheduledRun[target] = today;
                        var count = await _backup.GenerateBackupAsync(stoppingToken);
                        _logger.LogInformation("[backup] scheduled-{Hour:D2}00: {Count} sinav yazildi", target, count);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[backup] scheduled tick hatasi");
            }

            try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
