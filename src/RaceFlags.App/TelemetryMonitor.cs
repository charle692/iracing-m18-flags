using Microsoft.Extensions.Logging.Abstractions;
using RaceFlags.Core;
using SVappsLAB.iRacingTelemetrySDK;

namespace RaceFlags.App;

// SDK source generator supplies TelemetryData; no manually implemented SDK wire parser.
[RequiredTelemetryVars([TelemetryVar.SessionFlags])]
internal sealed class TelemetryMonitor(BackgroundEngine engine, Action<string> log, string? ibtFile)
{
    public async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                var options = ibtFile is null ? null : new IBTOptions(ibtFile, playBackSpeedMultiplier: 1);
                await using var client = TelemetryClient<TelemetryData>.Create(NullLogger.Instance, options);
                var handlers = new TelemetryHandlers<TelemetryData>
                {
                    OnTelemetryUpdate = data =>
                    {
                        if (client.IsConnected && data.SessionFlags is { } sdkFlags)
                        {
                            engine.SetConnection(true);
                            // Preserve unsigned SDK mask even if the generated enum is signed.
                            engine.Sample((RaceFlags.Core.SessionFlags)unchecked((uint)Convert.ToInt64(sdkFlags)));
                        }
                        return Task.CompletedTask;
                    },
                    OnConnectStateChanged = state =>
                    {
                        engine.SetConnection(client.IsConnected);
                        return Task.CompletedTask;
                    },
                    OnError = ex =>
                    {
                        log("Telemetry SDK: " + ex.Message);
                        return Task.CompletedTask;
                    }
                };
                await client.Monitor(handlers, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { log("Telemetry monitor: " + ex.Message); }
            finally { engine.SetConnection(false); }

            // Replay is finite; don't automatically restart a completed recording.
            if (ibtFile is not null || token.IsCancellationRequested) return;
            try { await Task.Delay(TimeSpan.FromSeconds(2), token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        }
    }
}

