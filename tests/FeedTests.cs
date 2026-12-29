// Test this worker with a synthetic UIA provider only. No system application is contacted.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;

namespace ThreadGlance
{
    public class SidebarRow { public string Title; }
    public class SidebarReader
    {
        public static ManualResetEvent Started = new ManualResetEvent(false);
        public static ManualResetEvent Permit = new ManualResetEvent(false);
        public static int Calls;
        public static int Worker;
        public static bool IncorrectThread;
        public List<SidebarRow> Read()
        {
            Worker = Thread.CurrentThread.ManagedThreadId;
            IncorrectThread |= Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA;
            return new List<SidebarRow> { new SidebarRow { Title = "Demo" } };
        }
        public bool Activate(SidebarRow row)
        {
            Interlocked.Increment(ref Calls);
            IncorrectThread |= Thread.CurrentThread.ManagedThreadId != Worker;
            Started.Set();
            Permit.WaitOne(2000);
            return row.Title == "Demo";
        }
    }

    internal static class FeedTests
    {
        static int assertions;

        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            assertions++;
        }

        static void Until(Func<bool> ready)
        {
            var limit = DateTime.UtcNow.AddSeconds(5);
            while (!ready())
            {
                if (DateTime.UtcNow > limit) throw new TimeoutException("Worker test timed out");
                var frame = new DispatcherFrame();
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                    new Action(delegate { frame.Continue = false; }));
                Dispatcher.PushFrame(frame);
                Thread.Sleep(5);
            }
        }

        [STAThread]
        static void Main()
        {
            Dispatcher ui = Dispatcher.CurrentDispatcher;
            SidebarRow row = null;
            bool opened = false;
            int reads = 0;
            var queue = new ChatFeed(ui, list => {
                Check(ui.CheckAccess(), "display dispatched to main thread");
                row = list[0]; reads++;
            }, result => {
                Check(ui.CheckAccess(), "activation dispatched to main thread");
                opened = result;
            });
            try
            {
                Until(() => row != null);
                Check(!SidebarReader.IncorrectThread && SidebarReader.Worker != Thread.CurrentThread.ManagedThreadId, "dedicated MTA");
                Check(!queue.Open(null), "skip null");
                Check(queue.Open(row), "accept click");
                Check(SidebarReader.Started.WaitOne(2000), "worker started");
                Check(!queue.Open(row), "no overlapping invocation");
                SidebarReader.Permit.Set();
                Until(() => opened);
                Check(SidebarReader.Calls == 1 && !SidebarReader.IncorrectThread, "one activation only");
                queue.Pause(true);
                Check(!queue.Open(row), "reject while panel hidden");
                queue.Pause(false);
                Until(() => reads > 1);
            }
            finally { queue.Dispose(); }
            Check(!queue.Open(row), "ignore input after close");
            Console.WriteLine("PASS: {0} worker assertions", assertions);
        }
    }
}
