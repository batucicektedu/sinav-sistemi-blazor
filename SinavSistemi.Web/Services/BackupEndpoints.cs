namespace SinavSistemi.Web.Services;

public static class BackupEndpoints
{
    public static IEndpointRouteBuilder MapBackupEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/backup").RequireAuthorization();

        // En son yedegi indir — her rol (viewer dahil)
        group.MapGet("/exams/download", async (ExamBackupService backup, CancellationToken ct) =>
        {
            if (!File.Exists(backup.LatestPath))
            {
                await backup.GenerateBackupAsync(ct);
            }
            var bytes = await File.ReadAllBytesAsync(backup.LatestPath, ct);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "Sinav_Backup.xlsx");
        });

        // Manuel yedek tetikle — sadece admin
        group.MapPost("/exams/run", async (ExamBackupService backup, CancellationToken ct) =>
        {
            var count = await backup.GenerateBackupAsync(ct);
            return Results.Ok(new { message = $"Backup olusturuldu: {count} sinav.", count });
        }).RequireAuthorization(policy => policy.RequireRole("admin"));

        return routes;
    }
}
