// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// TS-01: Android 14/15/16 dataSync ForegroundService for running the lossless
// SIMISA@F shape packer safely in the background with capped worker threads.

#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Orts.Parsers.Msts;

namespace Orts.Android;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public sealed class TrainsetOptimizerService : Service
{
    public const string ActionStartPack = "org.openrails.android.OPTIMIZER_START_PACK";
    public const string ActionCancel = "org.openrails.android.OPTIMIZER_CANCEL";
    public const string ExtraTrainsetRoot = "trainsetRoot";
    public const string ExtraBackupRoot = "backupRoot";
    public const string ExtraKeepBackup = "keepBackup";

    const string ChannelId = "openrails_optimizer";
    const int NotificationId = 1301;

    static volatile bool _isRunning;
    static volatile bool _cancelRequested;
    static int _totalCount;
    static int _scannedCount;
    static int _compressedCount;
    static int _skippedCount;
    static long _savedBytes;
    static string _statusText = "Idle";
    static readonly ConcurrentQueue<string> _recentLogs = new();

    public static bool IsRunning => _isRunning;
    public static int TotalCount => _totalCount;
    public static int ScannedCount => _scannedCount;
    public static int CompressedCount => _compressedCount;
    public static int SkippedCount => _skippedCount;
    public static long SavedBytes => Interlocked.Read(ref _savedBytes);
    public static string StatusText => _statusText;
    public static string[] RecentLogs => _recentLogs.ToArray();

    public static event Action? StateChanged;

    CancellationTokenSource? _cts;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        string? action = intent?.Action;
        if (action == ActionCancel)
        {
            _cancelRequested = true;
            _cts?.Cancel();
            _statusText = "Cancelling...";
            NotifyState();
            return StartCommandResult.NotSticky;
        }

        if (_isRunning)
            return StartCommandResult.NotSticky;

        string? trainsetRoot = intent?.GetStringExtra(ExtraTrainsetRoot);
        string? backupRoot = intent?.GetStringExtra(ExtraBackupRoot);
        bool keepBackup = intent?.GetBooleanExtra(ExtraKeepBackup, true) ?? true;

        EnsureNotificationChannel();
        var notification = BuildNotification("Preparing TRAINSET shape optimization...");
        if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
            StartForeground(NotificationId, notification, ForegroundService.TypeDataSync);
        else
            StartForeground(NotificationId, notification);

        if (string.IsNullOrEmpty(trainsetRoot) || !Directory.Exists(trainsetRoot))
        {
            _statusText = "TRAINSET folder not found.";
            NotifyState();
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        backupRoot ??= Path.Combine(Path.GetDirectoryName(trainsetRoot) ?? trainsetRoot, "_optimizer_backup");

        _isRunning = true;
        _cancelRequested = false;
        _totalCount = 0;
        _scannedCount = 0;
        _compressedCount = 0;
        _skippedCount = 0;
        Interlocked.Exchange(ref _savedBytes, 0);
        while (_recentLogs.TryDequeue(out _)) { }
        _statusText = "Scanning .s shape files...";
        NotifyState();

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(() => RunBatch(trainsetRoot, backupRoot, keepBackup, token), token);
        return StartCommandResult.NotSticky;
    }

    public override void OnTimeout(int startId, ForegroundService fgsType)
    {
        // Android 15/16 dataSync timeout compliance: stop cleanly.
        _cancelRequested = true;
        _cts?.Cancel();
        _statusText = "Stopped by Android timeout (safe to resume).";
        NotifyState();
        StopSelf();
    }

    void RunBatch(string trainsetRoot, string backupRoot, bool keepBackup, CancellationToken token)
    {
        try
        {
            List<string> shapeFiles = Directory
                .EnumerateFiles(trainsetRoot, "*.s", SearchOption.AllDirectories)
                .Where(p => !p.Contains("_optimizer_backup", StringComparison.OrdinalIgnoreCase))
                .ToList();

            _totalCount = shapeFiles.Count;
            _statusText = $"Optimizing 0 / {_totalCount} shapes...";
            NotifyState();
            UpdateNotification(_statusText);

            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = 3, // thermal-friendly cap for Dimensity / mobile SoCs
                CancellationToken = token
            };

            Parallel.ForEach(shapeFiles, options, file =>
            {
                if (_cancelRequested || token.IsCancellationRequested)
                    return;

                var result = SimisaShapePacker.PackFile(
                    file,
                    trainsetRoot,
                    backupRoot,
                    keepBackup,
                    () => _cancelRequested || token.IsCancellationRequested);

                int scanned = Interlocked.Increment(ref _scannedCount);
                if (result.Status == ShapePackStatus.Compressed)
                {
                    Interlocked.Increment(ref _compressedCount);
                    Interlocked.Add(ref _savedBytes, result.SavedBytes);
                }
                else
                {
                    Interlocked.Increment(ref _skippedCount);
                    if (result.Status == ShapePackStatus.Failed || result.Status == ShapePackStatus.SkippedUnsupported)
                        PushLog($"SKIP {Path.GetFileName(file)}: {result.Message}");
                }

                if (scanned % 10 == 0 || scanned == _totalCount)
                {
                    double mb = Interlocked.Read(ref _savedBytes) / (1024.0 * 1024.0);
                    _statusText = $"Scanning {scanned}/{_totalCount} | Packed {_compressedCount} | Saved {mb:F1} MB";
                    UpdateNotification(_statusText);
                    NotifyState();
                }
            });

            double finalMb = Interlocked.Read(ref _savedBytes) / (1024.0 * 1024.0);
            _statusText = _cancelRequested
                ? $"Cancelled at {_scannedCount}/{_totalCount}. Packed {_compressedCount}, saved {finalMb:F1} MB."
                : $"Done! Scanned {_scannedCount}, packed {_compressedCount}, skipped {_skippedCount}, saved {finalMb:F1} MB.";
            UpdateNotification(_statusText);
        }
        catch (System.OperationCanceledException)
        {
            double finalMb = Interlocked.Read(ref _savedBytes) / (1024.0 * 1024.0);
            _statusText = $"Cancelled at {_scannedCount}/{_totalCount}. Saved {finalMb:F1} MB.";
        }
        catch (Exception ex)
        {
            _statusText = $"Optimizer error: {ex.Message}";
            PushLog(ex.ToString());
        }
        finally
        {
            _isRunning = false;
            NotifyState();
            StopForeground(StopForegroundFlags.Remove);
            StopSelf();
        }
    }

    static void PushLog(string line)
    {
        _recentLogs.Enqueue(line);
        while (_recentLogs.Count > 40)
            _recentLogs.TryDequeue(out _);
    }

    static void NotifyState() => StateChanged?.Invoke();

    void EnsureNotificationChannel()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.O)
            return;
        var mgr = (NotificationManager?)GetSystemService(NotificationService);
        if (mgr?.GetNotificationChannel(ChannelId) != null)
            return;
        var channel = new NotificationChannel(ChannelId, "Open Rails Optimizer", NotificationImportance.Low)
        {
            Description = "Shows progress while optimizing TRAINSET shape files"
        };
        mgr?.CreateNotificationChannel(channel);
    }

    Notification BuildNotification(string text)
    {
        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        builder.SetContentTitle("Open Rails TRAINSET Optimizer")
            .SetContentText(text)
            .SetSmallIcon(global::Android.Resource.Drawable.StatNotifySync)
            .SetOngoing(true);
        return builder.Build();
    }

    void UpdateNotification(string text)
    {
        var mgr = (NotificationManager?)GetSystemService(NotificationService);
        mgr?.Notify(NotificationId, BuildNotification(text));
    }

    public static void RequestCancel(Context context)
    {
        var intent = new Intent(context, typeof(TrainsetOptimizerService));
        intent.SetAction(ActionCancel);
        context.StartService(intent);
    }
}
