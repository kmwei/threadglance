// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Threading;

namespace ThreadGlance
{
    // One MTA worker owns all UI Automation objects. It never blocks the WPF
    // dispatcher, and never queues two activations behind a slow provider.
    internal sealed class ChatFeed : IDisposable
    {
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object();
        readonly Dispatcher dispatcher;
        readonly Action<List<SidebarRow>> display;
        readonly Action<bool> activated;
        volatile bool ended, paused;
        bool busy;
        SidebarRow pending;

        internal ChatFeed(Dispatcher dispatcher, Action<List<SidebarRow>> display, Action<bool> activated)
        {
            this.dispatcher = dispatcher;
            this.display = display;
            this.activated = activated;
            var worker = new Thread(Loop) { IsBackground = true, Name = "ThreadGlance Recents" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        internal bool Open(SidebarRow row)
        {
            lock (gate)
            {
                if (busy || ended || paused || row == null) return false;
                pending = row;
                busy = true;
                wake.Set();
                return true;
            }
        }

        internal void Pause(bool value)
        {
            lock (gate)
            {
                if (ended) return;
                paused = value;
                if (value && pending != null) { pending = null; busy = false; }
                wake.Set();
            }
        }

        void Post(Action action)
        {
            if (!ended && !dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(new Action(delegate { if (!ended && !paused) action(); }));
        }

        void Loop()
        {
            SidebarReader reader = null;
            try
            {
                while (!ended)
                {
                    if (paused) { wake.WaitOne(); continue; }
                    SidebarRow request;
                    lock (gate) { request = pending; pending = null; }
                    if (request != null)
                    {
                        bool ok = false;
                        try { ok = !paused && !ended && reader != null && reader.Activate(request); }
                        catch (Exception) { reader = null; }
                        lock (gate) busy = false;
                        Post(delegate { activated(ok); });
                        if (ok) wake.WaitOne(520);
                        continue;
                    }
                    List<SidebarRow> result = null;
                    try
                    {
                        if (reader == null) reader = new SidebarReader();
                        result = reader.Read();
                    }
                    catch (Exception) { reader = null; }
                    Post(delegate { display(result); });
                    wake.WaitOne(4000);
                }
            }
            finally { lock (gate) wake.Dispose(); }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (ended) return;
                ended = true;
                pending = null;
                wake.Set();
            }
        }
    }
}
