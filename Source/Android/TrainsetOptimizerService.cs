// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// TS-01 + TS-02: Android 14/15/16 dataSync ForegroundService for running both
// lossless SIMISA@F shape packing and SHA256 deduplication safely in the background
// with live percentage progress, notification bar updates, and thermal caps.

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
    public const string ActionDedupScan = "org.openrails.android.OPTIMIZER_DEDUP_SCAN";
    public const string ActionDedupApply = "org.openrails.android.OPTIMIZER_DEDUP_APPLY";
    public const string ActionDedupRemove = "org.openrails.android.OPTIMIZER_DEDUP_REMOVE";
    public const string ActionDedupRestore = "org.openrails.android.OPTIMIZER_DEDUP_RESTORE";
    public const string ActionCancel = "org.openrails.android.OPTIMIZER_CANCEL";

    public const string ExtraTrainsDir = "trainsDir";
    public const string ExtraTrainsetRoot = "trainsetRoot";
    public const string ExtraBackupRoot = "backupRoot";
    public const string ExtraKeepBackup = "keepBackup";

    const string ChannelId = "openrails_optimizer";
    const int NotificationId = 1301;

    static volatile bool _isRunning;
    static volatile bool _cancelRequested;
    static volatile int _progressPercent;
    static int _totalCount;
    static int _scannedCount;
    static int _compressedCount;
    static int _skippedCount;
    static long _savedBytes;
    static string _activeLabel = "Optimizer";
    static string _statusText = "Idle";
    static readonly ConcurrentQueue<string> _recentLogs = new();

    public static bool IsRunning => _isRunning;
    public static int ProgressPercent => _progressPercent;
    public static int TotalCount => _totalCount;
    public static int ScannedCount => _scannedCount;
    public static int CompressedCount => _compressedCount;
    public static int SkippedCount => _skippedCount;
    public static long SavedBytes => Interlocked.Read(ref _savedBytes);
    public static string ActiveLabel => _activeLabel;
    public static string StatusText => _statusText;
    public static string[] RecentLogs => _recentLogs.ToArray();

    public static event Action? StateChanged;

    CancellationTokenSource? _cts;

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        string action = intent?.Action ?? ActionStartPack;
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
        string? trainsDir = intent?.GetStringExtra(ExtraTrainsDir);
        string? backupRoot = intent?.GetStringExtra(ExtraBackupRoot);
        bool keepBackup = intent?.GetBooleanExtra(ExtraKeepBackup, true) ?? true;

        EnsureNotificationChannel();
        _activeLabel = action switch
        {
            ActionDedupScan => "Dedup Scan",
            ActionDedupApply => "Applying Dedup",
            ActionDedupRemove => "Removing Dupes",
            ActionDedupRestore => "Restoring Files",
            _ => "Packing Shapes"
        };
        _progressPercent = 0;

        var notification = BuildNotification(_activeLabel, "Starting...", 0);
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

        trainsDir ??= Path.GetDirectoryName(trainsetRoot) ?? trainsetRoot;
        backupRoot ??= Path.Combine(trainsDir, "_optimizer_backup");

        _isRunning = true;
        _cancelRequested = false;
        _totalCount = 0;
        _scannedCount = 0;
        _compressedCount = 0;
        _skippedCount = 0;
        Interlocked.Exchange(ref _savedBytes, 0);
        while (_recentLogs.TryDequeue(out _)) { }
        _statusText = "Starting...";
        NotifyState();

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(() =>
        {
            switch (action)
            {
                case ActionDedupScan:
                    RunDedupScan(trainsetRoot, token);
                    break;
                case ActionDedupApply:
                    RunDedupApply(trainsDir, trainsetRoot, token);
                    break;
                case ActionDedupRemove:
                    RunDedupRemove(trainsDir, token);
                    break;
                case ActionDedupRestore:
                    RunDedupRestore(trainsDir, token);
                    break;
                default:
                    RunPackBatch(trainsetRoot, backupRoot, keepBackup, token);
                    break;
            }
        }, token);

        return StartCommandResult.NotSticky;
    }

    public override void OnTimeout(int startId, ForegroundService fgsType)
    {
        _cancelRequested = true;
        _cts?.Cancel();
        _statusText = "Stopped by Android timeout (safe to resume).";
        NotifyState();
        StopSelf();
    }

    void ReportProgress(int percent, string text)
    {
        _progressPercent = Math.Clamp(percent, 0, 100);
        _statusText = text;
        UpdateNotification(_activeLabel, text, _progressPercent);
        NotifyState();
    }

    void FinishJob(string summary)
    {
        _progressPercent = 100;
        _statusText = summary;
        _isRunning = false;
        NotifyState();
        UpdateNotification(_activeLabel, summary, 100);
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    void RunDedupScan(string trainsetRoot, CancellationToken token)
    {
        try
        {
            var scan = ORTS.Common.TrainsetDedupCache.DryRunScan(
                trainsetRoot,
                () => _cancelRequested || token.IsCancellationRequested,
                ReportProgress);
            double mb = scan.ReclaimableBytes / (1024.0 * 1024.0);
            FinishJob(_cancelRequested
                ? "Dedup scan cancelled."
                : $"Dedup scan: {scan.DuplicateGroupCount:N0} groups, {scan.DuplicateFileCount:N0} dupes, {mb:F1} MB reclaimable.");
        }
        catch (Exception ex)
        {
            PushLog(ex.Message);
            FinishJob($"Dedup scan error: {ex.Message}");
        }
    }

    void RunDedupApply(string trainsDir, string trainsetRoot, CancellationToken token)
    {
        try
        {
            var (groups, mapped, bytes) = ORTS.Common.TrainsetDedupCache.ApplyDedup(
                trainsDir,
                trainsetRoot,
                () => _cancelRequested || token.IsCancellationRequested,
                ReportProgress);
            double mb = bytes / (1024.0 * 1024.0);
            FinishJob(_cancelRequested
                ? "Dedup apply cancelled."
                : $"Dedup applied: {groups:N0} groups, {mapped:N0} files mapped ({mb:F1} MB ready).");
        }
        catch (Exception ex)
        {
            PushLog(ex.Message);
            FinishJob($"Dedup apply error: {ex.Message}");
        }
    }

    void RunDedupRemove(string trainsDir, CancellationToken token)
    {
        try
        {
            var (removed, skipped, freed) = ORTS.Common.TrainsetDedupCache.VerifyAndRemoveOriginals(
                trainsDir,
                () => _cancelRequested || token.IsCancellationRequested,
                ReportProgress);
            double mb = freed / (1024.0 * 1024.0);
            FinishJob(_cancelRequested
                ? "Dedup cleanup cancelled."
                : $"Dedup cleanup: removed {removed:N0}, skipped {skipped:N0}, freed {mb:F1} MB.");
        }
        catch (Exception ex)
        {
            PushLog(ex.Message);
            FinishJob($"Dedup cleanup error: {ex.Message}");
        }
    }

    void RunDedupRestore(string trainsDir, CancellationToken token)
    {
        try
        {
            var (restored, failed) = ORTS.Common.TrainsetDedupCache.RestoreOriginals(
                trainsDir,
                () => _cancelRequested || token.IsCancellationRequested,
                ReportProgress);
            FinishJob(_cancelRequested
                ? "Dedup restore cancelled."
                : $"Dedup restore: {restored:N0} files restored ({failed} failed).");
        }
        catch (Exception ex)
        {
            PushLog(ex.Message);
            FinishJob($"Dedup restore error: {ex.Message}");
        }
    }

    void RunPackBatch(string trainsetRoot, string backupRoot, bool keepBackup, CancellationToken token)
    {
        try
        {
            ReportProgress(0, "Listing .s shape files...");
            List<string> shapeFiles = Directory
                .EnumerateFiles(trainsetRoot, "*.s", SearchOption.AllDirectories)
                .Where(p => !p.Contains("_optimizer_backup", StringComparison.OrdinalIgnoreCase))
                .ToList();

            _totalCount = shapeFiles.Count;
            if (_totalCount == 0)
            {
                FinishJob("No .s shape files found.");
                return;
            }

            ReportProgress(0, $"Packing 0/{_totalCount:N0} shapes...");

            var options = new ParallelOptions
            {
                // Single-stream packing prevents simultaneous 45-224 MB shape allocations on Android.
                MaxDegreeOfParallelism = 1,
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

                if (scanned % 5 == 0 || scanned == _totalCount || result.Status == ShapePackStatus.Compressed)
                {
                    int pct = (int)(100.0 * scanned / _totalCount);
                    double mb = Interlocked.Read(ref _savedBytes) / (1024.0 * 1024.0);
                    ReportProgress(pct, $"Packing {scanned:N0}/{_totalCount:N0} · {_compressedCount:N0} packed · {mb:F1} MB saved");
                }
            });

            double finalMb = Interlocked.Read(ref _savedBytes) / (1024.0 * 1024.0);
            FinishJob(_cancelRequested
                ? $"Cancelled at {_scannedCount:N0}/{_totalCount:N0}. Packed {_compressedCount:N0}, saved {finalMb:F1} MB."
                : $"Done! Packed {_compressedCount:N0}/{_totalCount:N0}, skipped {_skippedCount:N0}, saved {finalMb:F1} MB.");
        }
        catch (System.OperationCanceledException)
        {
            double finalMb = Interlocked.Read(ref _savedBytes) / (1024.0 * 1024.0);
            FinishJob($"Cancelled at {_scannedCount:N0}/{_totalCount:N0}. Saved {finalMb:F1} MB.");
        }
        catch (Exception ex)
        {
            PushLog(ex.ToString());
            FinishJob($"Optimizer error: {ex.Message}");
        }
    }

    static void PushLog(string line)
    {
        try { global::Android.Util.Log.Info("OpenRailsOpt", line); } catch { }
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
            Description = "Shows progress while optimizing TRAINSET files"
        };
        mgr?.CreateNotificationChannel(channel);
    }

    Notification BuildNotification(string title, string text, int percent)
    {
        var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
            ? new Notification.Builder(this, ChannelId)
            : new Notification.Builder(this);

        builder.SetContentTitle($"Open Rails · {title} ({percent}%)")
            .SetContentText(text)
            .SetSmallIcon(global::Android.Resource.Drawable.StatNotifySync)
            .SetProgress(100, Math.Clamp(percent, 0, 100), false)
            .SetOngoing(true);
        return builder.Build();
    }

    void UpdateNotification(string title, string text, int percent)
    {
        var mgr = (NotificationManager?)GetSystemService(NotificationService);
        mgr?.Notify(NotificationId, BuildNotification(title, text, percent));
    }

    public static void StartAction(Context context, string action, string trainsDir, string trainsetRoot, string? backupRoot = null, bool keepBackup = true)
    {
        var intent = new Intent(context, typeof(TrainsetOptimizerService));
        intent.SetAction(action);
        intent.PutExtra(ExtraTrainsDir, trainsDir);
        intent.PutExtra(ExtraTrainsetRoot, trainsetRoot);
        if (backupRoot != null)
            intent.PutExtra(ExtraBackupRoot, backupRoot);
        intent.PutExtra(ExtraKeepBackup, keepBackup);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            context.StartForegroundService(intent);
        else
            context.StartService(intent);
    }

    public static void RequestCancel(Context context)
    {
        var intent = new Intent(context, typeof(TrainsetOptimizerService));
        intent.SetAction(ActionCancel);
        context.StartService(intent);
    }
}
