// COPYRIGHT 2026 by the Open Rails project.
//
// This file is part of Open Rails.
//
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Diagnostics;

namespace ORTS.Common
{
    /// <summary>Last-chance managed crash logging; never handles or suppresses the crash.</summary>
    public static class CrashLogger
    {
        static int installed;
        static int logging;

        public static void Install()
        {
            if (System.Threading.Interlocked.Exchange(ref installed, 1) != 0)
                return;

            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
#if ANDROID
            global::Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += OnAndroidUnhandledException;
#endif
        }

        static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
        {
            LogAndFlush(args.ExceptionObject as Exception ?? new Exception(args.ExceptionObject?.ToString() ?? "Unknown unhandled exception"));
        }

#if ANDROID
        static void OnAndroidUnhandledException(object sender, global::Android.Runtime.RaiseThrowableEventArgs args)
        {
            var ex = args.Exception;
            // Known MonoGame 3.8.6 Android bug: ScreenReceiver.OnUnlocked() throws NRE when
            // locking/unlocking the device while the game window is paused or null.
            if (ex is NullReferenceException &&
                ex.StackTrace != null &&
                ex.StackTrace.Contains("Microsoft.Xna.Framework.ScreenReceiver.OnUnlocked", StringComparison.Ordinal))
            {
                try { Console.WriteLine("Suppressed known MonoGame ScreenReceiver.OnUnlocked NRE."); } catch { }
                args.Handled = true;
                return;
            }
            LogAndFlush(ex);
        }
#endif

        public static void LogAndFlush(Exception error)
        {
            // Avoid recursive logging if an output throws while reporting this exception.
            if (System.Threading.Interlocked.Exchange(ref logging, 1) != 0)
                return;
            try
            {
                try { Console.Error.WriteLine("Fatal managed exception: {0}", error); } catch { }
                try { Trace.TraceError("Fatal managed exception: {0}", error); } catch { }
            }
            catch { }
            finally
            {
                Flush();
                System.Threading.Interlocked.Exchange(ref logging, 0);
            }
        }

        public static void Flush()
        {
            // ORTraceListener and FileTeeLogger forward these calls to their outputs.
            try { Trace.Flush(); } catch { }
            try { Console.Out.Flush(); } catch { }
            if (!ReferenceEquals(Console.Error, Console.Out))
            {
                try { Console.Error.Flush(); } catch { }
            }
        }
    }
}
