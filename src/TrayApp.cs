using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace TrayDisplays
{
    // Notification area icon: left click = display panel, right click = menu.
    // The menu and the icon are rebuilt only when the configuration changes (signature).
    internal sealed class TrayApp : IDisposable
    {
        // The icon is drawn at 32x32; the taskbar scales it down.
        private const int IconSize = 32;
        private const int IconMargin = 3;

        private static readonly Color IconOn = Color.FromArgb(228, 236, 244);
        private static readonly Color IconOnBorder = Color.FromArgb(120, 140, 162);
        private static readonly Color IconPrimary = Color.FromArgb(236, 170, 90);
        private static readonly Color IconOff = Color.FromArgb(110, 120, 132);

        private readonly DisplayState _state;
        private readonly PopupForm _popup;
        private readonly NotifyIcon _icon;
        private readonly ContextMenuStrip _menu;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly DisplayFilter _filter;

        private Icon _iconImage = null;
        private IntPtr _iconHandle = IntPtr.Zero;
        private string _signature = null;
        private bool _disposed = false;

        // True once an update is installed: Program then starts the new exe.
        public bool RestartRequested { get; private set; }

        public TrayApp(DisplayState state)
        {
            _state = state;

            _popup = new PopupForm(state);

            _menu = new ContextMenuStrip();
            _menu.ShowImageMargin = false;
            _menu.ShowCheckMargin = true;

            _icon = new NotifyIcon();
            _icon.Text = L.T("tray.tooltip");
            _icon.ContextMenuStrip = _menu;
            _icon.Visible = true;
            _icon.MouseClick += OnTrayMouseClick;

            _filter = new DisplayFilter(this);
            Application.AddMessageFilter(_filter);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 1500;
            _timer.Tick += delegate { Rebuild(); };
            _timer.Start();

            Rebuild();
            StartUpdateCheck();
        }

        // Looks for a newer release in the background; dialogs come back to the UI thread.
        private void StartUpdateCheck()
        {
            // Created by the WinForms controls above.
            SynchronizationContext ui = SynchronizationContext.Current;
            Thread worker = new Thread(delegate()
            {
                Updater.Cleanup(Application.ExecutablePath);

                Version current = Updater.CurrentVersion;
                if (current == new Version(0, 0, 0))
                {
                    return; // local build: do not replace it with a release
                }

                UpdateInfo update;
                try
                {
                    update = Updater.Check(current);
                }
                catch (Exception)
                {
                    return; // offline or GitHub unavailable: stay silent at startup
                }
                if (update != null)
                {
                    ui.Post(delegate { OfferUpdate(update); }, null);
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void OfferUpdate(UpdateInfo update)
        {
            string question = L.T("update.available", update.Version, Updater.CurrentVersion);
            if (Ask(question, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return; // offered again at the next start
            }

            SynchronizationContext ui = SynchronizationContext.Current;
            Thread worker = new Thread(delegate()
            {
                try
                {
                    Updater.Install(update, Application.ExecutablePath);
                }
                catch (Exception ex)
                {
                    ui.Post(delegate { ReportUpdateFailure(ex.Message); }, null);
                    return;
                }
                ui.Post(delegate { RestartRequested = true; Quit(); }, null);
            });
            // Foreground thread: quitting during the installation must not interrupt it.
            worker.Start();
        }

        private void ReportUpdateFailure(string error)
        {
            string question = L.T("update.failed", error);
            if (Ask(question, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                System.Diagnostics.Process.Start(Updater.ReleasesPage);
            }
        }

        // Without a topmost owner window, the dialog may open behind the others.
        private static DialogResult Ask(string text, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            using (Form owner = new Form())
            {
                owner.TopMost = true;
                return MessageBox.Show(owner, text, "Tray Displays", buttons, icon);
            }
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _popup.ToggleVisibility();
            }
        }

        // Reads the configuration again and, if it changed, redraws the icon and the menu.
        public void Rebuild()
        {
            string status = null;
            try
            {
                _state.Refresh();
            }
            catch (Exception ex)
            {
                status = L.T("status.refreshFailed", ex.Message);
            }

            string signature = BuildSignature();
            if (signature != _signature)
            {
                _signature = signature;
                RebuildMenu();
                RebuildIcon();
            }

            if (_popup.Visible)
            {
                _popup.UpdateLayout();
                if (status != null)
                {
                    _popup.SetStatus(status);
                }
            }
        }

        private string BuildSignature()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(_state.DesktopBounds.ToString());
            foreach (Screen s in _state.Screens)
            {
                sb.Append('|');
                sb.Append(s.Bounds.ToString());
                sb.Append(s.Enabled ? "on" : "off");
                sb.Append(s.IsPrimary ? "primary" : "");
                sb.Append(s.Title);
                sb.Append(s.SizeText);
            }
            return sb.ToString();
        }

        private void RebuildMenu()
        {
            _menu.Items.Clear();

            _menu.Items.Add(MenuItem(L.T("menu.show"), delegate { _popup.ToggleVisibility(); }));
            _menu.Items.Add(new ToolStripSeparator());

            foreach (Screen s in _state.Screens)
            {
                Screen captured = s;
                string text = captured.Enabled
                    ? string.Format("{0} · {1}", captured.Title, captured.SizeText)
                    : L.T("menu.off", captured.Title);
                ToolStripMenuItem item = MenuItem(text, delegate { Report(_state.Toggle(captured)); });
                item.Checked = captured.Enabled;
                _menu.Items.Add(item);
            }

            _menu.Items.Add(new ToolStripSeparator());
            foreach (Screen s in _state.Screens)
            {
                if (!s.Enabled) continue;
                Screen captured = s;
                ToolStripMenuItem item = MenuItem(
                    L.T("menu.primary", captured.Title),
                    delegate { Report(_state.SetPrimary(captured)); });
                item.Checked = captured.IsPrimary;
                _menu.Items.Add(item);
            }

            // Always offered: after the application restarts, displays that were already off
            // are unknown, but this command still turns them back on.
            _menu.Items.Add(MenuItem(L.T("menu.restoreAll"), delegate { Report(_state.RestoreAll()); }));

            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(LanguageMenu());
            ToolStripMenuItem version = new ToolStripMenuItem("Tray Displays " + Updater.VersionLabel);
            version.Enabled = false;
            _menu.Items.Add(version);
            _menu.Items.Add(MenuItem(L.T("menu.quit"), delegate { Quit(); }));
        }

        private ToolStripMenuItem LanguageMenu()
        {
            ToolStripMenuItem menu = new ToolStripMenuItem(L.T("menu.language"));
            ToolStripDropDownMenu dropDown = (ToolStripDropDownMenu)menu.DropDown;
            dropDown.ShowImageMargin = false;
            dropDown.ShowCheckMargin = true;

            AddLanguage(menu, L.Auto, L.T("menu.languageAuto"));
            for (int i = 0; i < L.Codes.Length; i++)
            {
                AddLanguage(menu, L.Codes[i], L.Names[i]);
            }
            return menu;
        }

        private void AddLanguage(ToolStripMenuItem menu, string code, string name)
        {
            ToolStripMenuItem item = MenuItem(name, delegate { ChangeLanguage(code); });
            item.Checked = L.Setting == code;
            menu.DropDownItems.Add(item);
        }

        private void ChangeLanguage(string code)
        {
            L.Save(code);
            _icon.Text = L.T("tray.tooltip");
            _signature = null; // forces the menu to be rebuilt
            Rebuild();
        }

        private static ToolStripMenuItem MenuItem(string text, EventHandler handler)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Click += handler;
            return item;
        }

        // Draws the icon: mirrors the display layout (dashed = turned off).
        private void RebuildIcon()
        {
            Bitmap bmp = new Bitmap(IconSize, IconSize);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                Rectangle desktop = _state.DesktopBounds;
                if (desktop.Width <= 0 || desktop.Height <= 0)
                {
                    desktop = new Rectangle(0, 0, 1, 1);
                }
                float scale = Math.Min(
                    (float)(IconSize - 2 * IconMargin) / (float)desktop.Width,
                    (float)(IconSize - 2 * IconMargin) / (float)desktop.Height);

                foreach (Screen s in _state.Screens)
                {
                    int x = IconMargin + (int)Math.Round((s.Bounds.Left - desktop.Left) * scale);
                    int y = IconMargin + (int)Math.Round((s.Bounds.Top - desktop.Top) * scale);
                    int w = Math.Max(3, (int)Math.Round(s.Bounds.Width * scale));
                    int h = Math.Max(3, (int)Math.Round(s.Bounds.Height * scale));
                    Rectangle r = new Rectangle(x, y, w, h);

                    if (s.Enabled)
                    {
                        using (SolidBrush brush = new SolidBrush(IconOn))
                        {
                            g.FillRectangle(brush, r);
                        }
                        using (Pen pen = new Pen(s.IsPrimary ? IconPrimary : IconOnBorder))
                        {
                            g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                        }
                        if (s.IsPrimary)
                        {
                            // small corner square: marks the main display
                            using (SolidBrush accent = new SolidBrush(IconPrimary))
                            {
                                g.FillRectangle(accent, r.X + 1, r.Y + 1, 3, 3);
                            }
                        }
                    }
                    else
                    {
                        using (Pen pen = new Pen(IconOff))
                        {
                            pen.DashStyle = DashStyle.Dash;
                            g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1);
                        }
                    }
                }
            }

            IntPtr handle = bmp.GetHicon();
            Icon image = Icon.FromHandle(handle);

            ReleaseIcon();
            _iconHandle = handle;
            _iconImage = image;
            _icon.Icon = image;

            bmp.Dispose();
        }

        private void ReleaseIcon()
        {
            if (_iconImage != null)
            {
                _iconImage.Dispose();
                _iconImage = null;
            }
            if (_iconHandle != IntPtr.Zero)
            {
                Native.DestroyIcon(_iconHandle);
                _iconHandle = IntPtr.Zero;
            }
        }

        // Shows an error in the panel; the state is read again after each action.
        private void Report(string error)
        {
            if (error != null)
            {
                _popup.SetStatus(error);
                MessageBox.Show(error, "Tray Displays", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            Rebuild();
        }

        private void Quit()
        {
            Application.Exit();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            _timer.Stop();
            Application.RemoveMessageFilter(_filter);
            _icon.Visible = false;
            ReleaseIcon();
            _icon.Dispose();
            _menu.Dispose();
            _popup.Dispose();
        }
    }

    // Message filter: WM_DISPLAYCHANGE is broadcast to every window,
    // so the application loop sees it without a dedicated window.
    internal sealed class DisplayFilter : IMessageFilter
    {
        private readonly TrayApp _app;

        public DisplayFilter(TrayApp app)
        {
            _app = app;
        }

        public bool PreFilterMessage(ref Message message)
        {
            if (message.Msg == Native.WmDisplayChange)
            {
                _app.Rebuild();
            }
            return false; // the message goes on to the windows
        }
    }
}
