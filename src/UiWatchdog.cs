using Playnite.SDK;
using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace HomeShelves
{
    // Logs when Playnite's UI thread stops responding for a second or more, with how long it was blocked, so delays in
    // the quick search can be told apart from Windows refusing focus.
    internal static class UiWatchdog
    {
        private static Thread _thread;
        private static volatile bool _running;
        private static long _lastAnswer;

        public static void Start(Dispatcher dispatcher)
        {
            if (_thread != null)
                return;
            _running = true;
            var clock = Stopwatch.StartNew();
            _lastAnswer = clock.ElapsedMilliseconds;
            _thread = new Thread(() =>
            {
                var blockedSince = -1L;
                while (_running)
                {
                    dispatcher.BeginInvoke(new Action(() => Interlocked.Exchange(ref _lastAnswer, clock.ElapsedMilliseconds)), DispatcherPriority.Send);
                    Thread.Sleep(100);
                    var silent = clock.ElapsedMilliseconds - Interlocked.Read(ref _lastAnswer);
                    if (silent >= 1000 && blockedSince < 0)
                        blockedSince = Interlocked.Read(ref _lastAnswer);
                    else if (silent < 300 && blockedSince >= 0)
                    {
                        var started = DateTime.Now.AddMilliseconds(blockedSince - clock.ElapsedMilliseconds);
                        LogManager.GetLogger().Warn($"Home Shelves: Playnite's UI thread didn't respond for {clock.ElapsedMilliseconds - blockedSince} ms, from {started:HH:mm:ss.fff}.");
                        blockedSince = -1;
                    }
                }
            }) { IsBackground = true, Name = "Home Shelves UI watchdog" };
            _thread.Start();
        }

        public static void Stop() => _running = false;

        // Runs an action on the UI thread and logs it when it takes long enough to be felt.
        public static T Timed<T>(string what, Func<T> action)
        {
            var watch = Stopwatch.StartNew();
            try { return action(); }
            finally
            {
                if (watch.ElapsedMilliseconds >= 200)
                    LogManager.GetLogger().Warn($"Home Shelves: {what} took {watch.ElapsedMilliseconds} ms on the UI thread.");
            }
        }

        public static void Timed(string what, Action action) => Timed<object>(what, () => { action(); return null; });
    }
}
