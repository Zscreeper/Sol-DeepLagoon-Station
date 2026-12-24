using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using System.Threading.Tasks;
using Robust.Server.ServerStatus;

namespace Content.Server._DeepLagoon.DiscordLink;

public sealed partial class DiscordLinkSystem
{
    private const string MappingAuditPath = "/deeplagoon/discord/mapping_audit";
    private readonly Channel<MappingAuditEvent> _reports = Channel.CreateUnbounded<MappingAuditEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
    private volatile MappingAuditOutbox? _mappingOutbox;
    private Task? _mappingWriter;
    private volatile bool _stoppingMapping;

    internal bool MappingAuditEnabled => _enabled && _mappingWriter != null;

    internal void ReportMapping(MappingAuditEvent entry)
    {
        if (MappingAuditEnabled)
            _reports.Writer.TryWrite(entry);
    }

    private void StartMappingAudit(string root)
    {
        // Keep disk I/O, retries and serialization off the simulation thread.
        _mappingWriter = Task.Run(async () =>
        {
            var path = Path.Combine(root, "mapping-audit.sqlite3");
            while (true)
            {
                try
                {
                    _mappingOutbox ??= new MappingAuditOutbox(path);
                    while (await _reports.Reader.WaitToReadAsync())
                    {
                        while (_reports.Reader.TryPeek(out var entry))
                        {
                            _mappingOutbox.Add(entry);
                            _reports.Reader.TryRead(out _);
                        }
                    }
                    return;
                }
                catch (Exception e)
                {
                    Log.Error($"Mapping audit storage unavailable: {e.GetType().Name}");
                    if (!_stoppingMapping)
                        await Task.Delay(TimeSpan.FromSeconds(5));
                    else
                        return;
                }
            }
        });
    }

    private void StopMappingAudit()
    {
        _stoppingMapping = true;
        _reports.Writer.TryComplete();
        if (_mappingWriter?.Wait(TimeSpan.FromSeconds(5)) == false)
            Log.Error("Mapping audit writer did not finish before shutdown.");
    }

    private async Task<bool> HandleMappingAudit(IStatusHandlerContext context)
    {
        // POST [] reads a batch. POST [id, ...] confirms a delivered batch, idempotently.
        try
        {
            var queue = _mappingOutbox;
            if (queue == null)
            {
                await context.RespondErrorAsync(HttpStatusCode.ServiceUnavailable);
                return true;
            }
            var buffer = new byte[1025];
            var size = await context.RequestBody.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
            var ids = size == buffer.Length ? null : JsonSerializer.Deserialize<Guid[]>(buffer.AsSpan(0, size));
            if (ids == null || ids.Length > 20 || Array.IndexOf(ids, Guid.Empty) >= 0)
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            else if (ids.Length == 0)
                await context.RespondJsonAsync(queue.Pending());
            else
            {
                queue.Acknowledge(ids);
                await context.RespondNoContentAsync();
            }
        }
        catch (JsonException)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
        }
        catch (Microsoft.Data.Sqlite.SqliteException e)
        {
            Log.Warning($"Mapping audit unavailable: SQLite {e.SqliteErrorCode}");
            await context.RespondErrorAsync(HttpStatusCode.ServiceUnavailable);
        }
        return true;
    }
}
