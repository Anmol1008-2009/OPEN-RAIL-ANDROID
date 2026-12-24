// COPYRIGHT 2009 - 2024 by the Open Rails project.
//
// This file is part of Open Rails.
//
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

using System;
using System.IO;
using System.Text;

namespace ORTS.Common
{
    public class FileTeeLogger : TextWriter
    {
        public readonly TextWriter LogFile;
        public readonly TextWriter Console;
        readonly object SyncRoot = new object();
        long lastFlushTick = Environment.TickCount64;

        public FileTeeLogger(string fileName, TextWriter console)
        {
            LogFile = new StreamWriter(fileName, true, Encoding) { AutoFlush = false };
            Console = console;
        }

        public override Encoding Encoding
        {
            get
            {
                return Encoding.UTF8;
            }
        }

        void FlushIfDue()
        {
            long now = Environment.TickCount64;
            if (now - lastFlushTick >= 1000)
            {
                LogFile.Flush();
                lastFlushTick = now;
            }
        }

        public override void Write(char value)
        {
            lock (SyncRoot)
            {
                try
                {
                    Console.Write(value);
                }
                finally
                {
                    LogFile.Write(value);
                    FlushIfDue();
                }
            }
        }

        public override void Write(string value)
        {
            lock (SyncRoot)
            {
                try
                {
                    Console.Write(value);
                }
                finally
                {
                    LogFile.Write(value);
                    FlushIfDue();
                }
            }
        }

        public override void Write(char[] buffer, int index, int count)
        {
            lock (SyncRoot)
            {
                try
                {
                    Console.Write(buffer, index, count);
                }
                finally
                {
                    LogFile.Write(buffer, index, count);
                    FlushIfDue();
                }
            }
        }

        public override void Flush()
        {
            lock (SyncRoot)
            {
                try
                {
                    LogFile.Flush();
                }
                finally
                {
                    Console.Flush();
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
            {
                base.Dispose(disposing);
                return;
            }

            try
            {
                // Flushes this writer before disposing the owned file.
                base.Dispose(disposing);
            }
            finally
            {
                lock (SyncRoot)
                {
                    // The console writer belongs to the caller and must not be disposed here.
                    LogFile.Dispose();
                }
            }
        }
    }
}
