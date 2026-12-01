using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Ruoyu.Study.Student.Service;

internal sealed class LearningDeletionWorker(LearningRoutingDatabase database, LearningProvider provider,
    ILogger<LearningDeletionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        do
        {
            try
            {
                while (await DeliverAsync(stoppingToken)) { }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Learning deletion delivery will retry ({FailureType}).", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task<bool> DeliverAsync(CancellationToken ct)
    {
        await using var gate = database.Open();
        await gate.OpenAsync(ct);
        await using var transaction = await gate.BeginTransactionAsync(ct);
        var destination = await LearningRoutingDatabase.AcquireAsync(gate, ct);
        if (destination is null) return false;
        await using var pick = new NpgsqlCommand("SELECT student_id FROM learning_delete_outbox ORDER BY student_id LIMIT 1 FOR UPDATE SKIP LOCKED", gate);
        if (await pick.ExecuteScalarAsync(ct) is not Guid student) return false;
        using var response = await provider.SendAsync(HttpMethod.Delete, $"learners/{student:D}", null, destination, ct);
        if (!response.IsSuccessStatusCode) throw new LearningProviderUnavailableException();
        await using var acknowledge = new NpgsqlCommand("DELETE FROM learning_delete_outbox WHERE student_id=$1", gate);
        acknowledge.Parameters.AddWithValue(student);
        await acknowledge.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
