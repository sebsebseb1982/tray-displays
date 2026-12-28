using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace TrayDisplays
{
    internal sealed class Screen
    {
        public string DeviceName;          // \\.\DISPLAY2 (null when turned off: no monitor anymore)
        public int Number;                 // n of \\.\DISPLAYn, 0 if unknown (turned off)
        public string Name;                // friendly monitor name
        public Rectangle Bounds;           // physical pixels in the virtual desktop
        public int Width;
        public int Height;
        public int RefreshHz;
        public bool IsPrimary;
        public bool Enabled;
        public int[] BaselinePaths = new int[0];   // path indices in the "everything on" snapshot
        public string DetachedTarget;      // output of a plugged but dark display, not in the snapshot

        public string SizeText
        {
            get
            {
                if (this.RefreshHz > 0)
                {
                    return string.Format("{0}×{1} @ {2} Hz", this.Width, this.Height, this.RefreshHz);
                }
                return string.Format("{0}×{1}", this.Width, this.Height);
            }
        }

        public string Title
        {
            get
            {
                string name = string.IsNullOrEmpty(this.Name) ? this.DeviceName : this.Name;
                if (string.IsNullOrEmpty(name))
                {
                    name = L.T("screen.unnamed");
                }
                return name;
            }
        }

        public override string ToString()
        {
            return string.Format("{0} {1} {2}{3}", this.Title, this.SizeText, this.Bounds.Location,
                this.Enabled ? "" : " (off)");
        }
    }

    internal sealed class MonitorEntry
    {
        public string Device;
        public Rectangle Bounds;
        public bool IsPrimary;
    }

    // Display state + operations (turn off / on / main display).
    // The snapshot (_baseline) is the configuration with every display on: the reference
    // from which the path flags are rebuilt at each toggle.
    internal sealed class DisplayState
    {
        private readonly List<Screen> _screens = new List<Screen>();
        private DisplayConfigData _baseline;
        private HashSet<int> _mappedPaths = new HashSet<int>();

        // Delegate kept alive so the GC does not collect it during EnumDisplayMonitors.
        private Native.MonitorEnumProc _callback;

        public List<Screen> Screens
        {
            get { return _screens; }
        }

        public int EnabledCount
        {
            get
            {
                int n = 0;
                foreach (Screen s in _screens)
                {
                    if (s.Enabled) n++;
                }
                return n;
            }
        }

        public int DisabledCount
        {
            get { return _screens.Count - this.EnabledCount; }
        }

        public bool HasDisabled
        {
            get { return this.DisabledCount > 0; }
        }

        public Screen PrimaryScreen
        {
            get
            {
                foreach (Screen s in _screens)
                {
                    if (s.Enabled && s.IsPrimary) return s;
                }
                return null;
            }
        }

        // Area covering every display, turned off ones included: used to draw the layout
        // (icon and panel), otherwise those would fall outside the frame.
        public Rectangle DesktopBounds
        {
            get
            {
                Rectangle r = Rectangle.Empty;
                foreach (Screen s in _screens)
                {
                    if (r.Width == 0 && r.Height == 0)
                    {
                        r = s.Bounds;
                    }
                    else
                    {
                        r = Rectangle.Union(r, s.Bounds);
                    }
                }
                return r;
            }
        }

        public void Refresh()
        {
            DisplayConfigData active = DisplayConfigData.Query(
                Native.QdcOnlyActivePaths | Native.QdcVirtualModeAware);
            List<MonitorEntry> monitors = EnumerateMonitors();

            Dictionary<Point, List<int>> baselineGroups = BuildPathGroups(this._baseline);
            HashSet<Point> livePositions = new HashSet<Point>();
            bool baselineStale = this._baseline == null;
            foreach (MonitorEntry m in monitors)
            {
                livePositions.Add(m.Bounds.Location);
                // An active monitor with no path at the same place in the snapshot: the layout changed
                // outside the application (main display, hot-plug...), the snapshot is stale.
                if (!baselineGroups.ContainsKey(m.Bounds.Location))
                {
                    baselineStale = true;
                }
            }

            // Nothing is off (or the snapshot is stale): the current configuration becomes the new
            // reference before looking for turned off displays, otherwise old positions would show
            // up as phantom "off" displays.
            if (monitors.Count > 0 && (baselineStale || baselineGroups.Count == monitors.Count))
            {
                this._baseline = active.Clone();
                baselineGroups = BuildPathGroups(this._baseline);
            }

            List<Screen> screens = new List<Screen>();

            // Active displays: present in the monitor list.
            foreach (MonitorEntry m in monitors)
            {
                Screen s = new Screen();
                s.DeviceName = m.Device;
                s.Bounds = m.Bounds;
                s.IsPrimary = m.IsPrimary;
                s.Enabled = true;
                s.Width = m.Bounds.Width;
                s.Height = m.Bounds.Height;

                // Details (resolution, Hz, monitor name) from the active paths.
                for (int i = 0; i < active.PathCount; i++)
                {
                    if (!active.PathIsActive(i)) continue;
                    if (!PathMatchesRect(active, i, m.Bounds)) continue;

                    int tm = active.TargetModeIndex(i);
                    if (tm != Native.InvalidModeIndex && tm < active.ModeCount
                        && active.ModeInfoType(tm) == Native.ModeTypeTarget)
                    {
                        Size res = active.TargetResolution(tm);
                        if (res.Width > 0 && res.Height > 0)
                        {
                            s.Width = res.Width;
                            s.Height = res.Height;
                        }
                        s.RefreshHz = active.TargetRefreshHz(tm);
                    }

                    string friendly = active.TargetFriendlyName(i) ?? MonitorFriendlyName(m.Device);
                    if (!string.IsNullOrEmpty(friendly))
                    {
                        s.Name = friendly;
                    }
                }

                if (string.IsNullOrEmpty(s.Name))
                {
                    s.Name = m.Device;
                }
                s.Number = ParseDisplayNumber(m.Device);

                List<int> bl;
                if (baselineGroups.TryGetValue(m.Bounds.Location, out bl))
                {
                    s.BaselinePaths = bl.ToArray();
                }
                screens.Add(s);
            }

            // Turned off displays: in the snapshot but no longer in the monitor list.
            foreach (KeyValuePair<Point, List<int>> kv in baselineGroups)
            {
                if (livePositions.Contains(kv.Key)) continue;

                int path = kv.Value[0];
                Size sourceSize = Size.Empty;
                int smi = this._baseline.SourceModeIndex(path);
                if (smi != Native.InvalidModeIndex && smi < this._baseline.ModeCount
                    && this._baseline.ModeInfoType(smi) == Native.ModeTypeSource)
                {
                    sourceSize = this._baseline.SourceSize(smi);
                }

                Screen s = new Screen();
                s.Name = this._baseline.TargetFriendlyName(path);
                s.Bounds = new Rectangle(kv.Key, sourceSize);
                s.Enabled = false;
                s.IsPrimary = false;
                s.BaselinePaths = kv.Value.ToArray();
                s.Width = sourceSize.Width;
                s.Height = sourceSize.Height;

                int tm = this._baseline.TargetModeIndex(path);
                if (tm != Native.InvalidModeIndex && tm < this._baseline.ModeCount
                    && this._baseline.ModeInfoType(tm) == Native.ModeTypeTarget)
                {
                    Size res = this._baseline.TargetResolution(tm);
                    if (res.Width > 0 && res.Height > 0)
                    {
                        s.Width = res.Width;
                        s.Height = res.Height;
                    }
                    s.RefreshHz = this._baseline.TargetRefreshHz(tm);
                }
                screens.Add(s);
            }

            // Plugged but dark displays missing from the snapshot (turned off before the application
            // started): available outputs without an active path. Their size is unknown while dark;
            // they are drawn to the right of the layout.
            DisplayConfigData all = DisplayConfigData.Query(Native.QdcAllPaths | Native.QdcVirtualModeAware);
            HashSet<string> known = TargetKeys(active);
            known.UnionWith(TargetKeys(this._baseline));
            Rectangle layout = Rectangle.Empty;
            foreach (Screen s in screens)
            {
                layout = layout.IsEmpty ? s.Bounds : Rectangle.Union(layout, s.Bounds);
            }
            int nextLeft = layout.Right;
            foreach (KeyValuePair<string, int> kv in FindDetachedPaths(all, known, SourceKeys(active)))
            {
                Screen s = new Screen();
                s.Name = all.TargetFriendlyName(kv.Value);
                s.DetachedTarget = kv.Key;
                s.Enabled = false;
                s.IsPrimary = false;
                s.Width = 1920;
                s.Height = 1080;
                s.Bounds = new Rectangle(nextLeft, layout.Top, s.Width, s.Height);
                nextLeft += s.Width;
                screens.Add(s);
            }

            HashSet<int> mapped = new HashSet<int>();
            foreach (Screen s in screens)
            {
                foreach (int idx in s.BaselinePaths)
                {
                    mapped.Add(idx);
                }
            }
            this._mappedPaths = mapped;

            _screens.Clear();
            _screens.AddRange(screens);
        }

        // Turns a display off or on by changing only the DISPLAYCONFIG_PATH_ACTIVE flag of the
        // snapshot paths (modes are kept as they are).
        public string Toggle(Screen target)
        {
            if (!target.Enabled && target.DetachedTarget != null)
            {
                return EnableDetached(target, true);
            }
            HashSet<int> activePaths;
            string error = ComputeToggle(target, out activePaths);
            if (error != null)
            {
                return error;
            }
            return ApplyPathFlags(activePaths, true);
        }

        // Same computation as Toggle, but validation only (SDC_VALIDATE): nothing is applied.
        public string ValidateToggle(Screen target)
        {
            if (!target.Enabled && target.DetachedTarget != null)
            {
                return EnableDetached(target, false);
            }
            HashSet<int> activePaths;
            string error = ComputeToggle(target, out activePaths);
            if (error != null)
            {
                return error;
            }
            return ApplyPathFlags(activePaths, false);
        }

        private string ComputeToggle(Screen target, out HashSet<int> activePaths)
        {
            activePaths = new HashSet<int>();

            if (target.Enabled)
            {
                foreach (Screen s in _screens)
                {
                    if (!s.Enabled || s == target) continue;
                    foreach (int idx in s.BaselinePaths) activePaths.Add(idx);
                }
                if (activePaths.Count == 0)
                {
                    return L.T("error.lastDisplay");
                }
                return null;
            }

            if (target.BaselinePaths.Length == 0)
            {
                return L.T("error.noPath");
            }

            foreach (Screen s in _screens)
            {
                if (!s.Enabled) continue;
                foreach (int idx in s.BaselinePaths) activePaths.Add(idx);
            }
            foreach (int idx in target.BaselinePaths) activePaths.Add(idx);
            return null;
        }

        // Turns every display back on. Displays turned off during this session get exactly their
        // snapshot paths back (deterministic), then dark displays unknown to the snapshot get a
        // path one by one. On failure, or if nothing is off, fall back to SDC_TOPOLOGY_EXTEND,
        // where Windows alone chooses what to turn on.
        public string RestoreAll()
        {
            if (!this.HasDisabled)
            {
                return RestoreByTopology();
            }

            bool cutFromBaseline = false;
            foreach (Screen s in _screens)
            {
                if (!s.Enabled && s.BaselinePaths.Length > 0) cutFromBaseline = true;
            }
            if (cutFromBaseline && ApplyPathFlags(new HashSet<int>(this._mappedPaths), true) != null)
            {
                return RestoreByTopology();
            }

            // Each activation calls Refresh(): take the up-to-date list at each turn.
            for (int attempt = 0; attempt < 8; attempt++)
            {
                Screen detached = null;
                foreach (Screen s in _screens)
                {
                    if (!s.Enabled && s.DetachedTarget != null) { detached = s; break; }
                }
                if (detached == null)
                {
                    return null;
                }
                if (EnableDetached(detached, true) != null)
                {
                    return RestoreByTopology();
                }
            }
            return null;
        }

        private string RestoreByTopology()
        {
            uint validate = Native.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero,
                Native.SdcTopologyExtend | Native.SdcValidate, IntPtr.Zero);
            if (validate != Native.ErrorSuccess)
            {
                return L.T("error.validationRefused", DescribeWinError(validate));
            }
            uint apply = Native.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero,
                Native.SdcTopologyExtend | Native.SdcApply, IntPtr.Zero);
            if (apply != Native.ErrorSuccess)
            {
                return L.T("error.applyRefused", DescribeWinError(apply));
            }
            this.Refresh();
            return null;
        }

        // Makes `target` the main display: its position becomes (0,0) and the other monitors
        // keep the same relative offset, through SetDisplayConfig.
        public string SetPrimary(Screen target)
        {
            if (!target.Enabled)
            {
                return L.T("error.enableBeforePrimary");
            }
            if (target.IsPrimary && target.Bounds.Left == 0 && target.Bounds.Top == 0)
            {
                return null; // already the main display
            }

            return ApplyPrimary(target, true);
        }

        // Validation only of a main display change (SDC_VALIDATE): nothing is applied.
        public string ValidatePrimary(Screen target)
        {
            if (!target.Enabled)
            {
                return L.T("error.enableBeforePrimary");
            }
            return ApplyPrimary(target, false);
        }

        // The main display is the one whose source is at (0,0): every active source is shifted by
        // the position of `target`, in a single configuration (no intermediate overlap).
        private string ApplyPrimary(Screen target, bool apply)
        {
            DisplayConfigData cfg = DisplayConfigData.Query(Native.QdcOnlyActivePaths | Native.QdcVirtualModeAware);
            cfg.ShiftSources(target.Bounds.Location);

            const uint baseFlags = Native.SdcUseSuppliedConfig | Native.SdcVirtualModeAware
                | Native.SdcAllowChanges;

            uint hr = cfg.Apply(baseFlags | Native.SdcValidate);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.validationRefused", DisplayConfigData.DescribeError(hr));
            }
            if (!apply)
            {
                return null;
            }

            hr = cfg.Apply(baseFlags | Native.SdcApply | Native.SdcSaveToDatabase);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.applyRefused", DisplayConfigData.DescribeError(hr));
            }

            // The snapshot is indexed by position: it follows the same shift as the active displays.
            if (this._baseline != null)
            {
                this._baseline.ShiftSources(target.Bounds.Location);
            }
            this.Refresh();
            return null;
        }

        // Position closest to `proposed` where `target` touches another active display by an edge,
        // without overlapping any; edges aligned within `tolerance` snap together.
        // Returns the current position if there is no possible spot.
        public Point SnapPosition(Screen target, Point proposed, int tolerance)
        {
            List<Rectangle> others = new List<Rectangle>();
            foreach (Screen s in _screens)
            {
                if (s.Enabled && s.Bounds.Location != target.Bounds.Location) others.Add(s.Bounds);
            }

            Size size = target.Bounds.Size;
            Point best = target.Bounds.Location;
            long bestDistance = long.MaxValue;
            List<Point> candidates = new List<Point>();
            foreach (Rectangle o in others)
            {
                // Left / right of `o`: y is free as long as the edges overlap.
                int y = Align(Clamp(proposed.Y, o.Top - size.Height + 1, o.Bottom - 1),
                    size.Height, o.Top, o.Bottom, tolerance);
                candidates.Add(new Point(o.Left - size.Width, y));
                candidates.Add(new Point(o.Right, y));
                // Above / below: x is free.
                int x = Align(Clamp(proposed.X, o.Left - size.Width + 1, o.Right - 1),
                    size.Width, o.Left, o.Right, tolerance);
                candidates.Add(new Point(x, o.Top - size.Height));
                candidates.Add(new Point(x, o.Bottom));
            }

            foreach (Point p in candidates)
            {
                Rectangle r = new Rectangle(p, size);
                bool overlaps = false;
                foreach (Rectangle o in others)
                {
                    if (r.IntersectsWith(o)) { overlaps = true; break; }
                }
                if (overlaps) continue;
                long dx = p.X - proposed.X;
                long dy = p.Y - proposed.Y;
                if (dx * dx + dy * dy < bestDistance)
                {
                    bestDistance = dx * dx + dy * dy;
                    best = p;
                }
            }
            return best;
        }

        private static int Clamp(int value, int min, int max)
        {
            return Math.Max(min, Math.Min(max, value));
        }

        // Aligns the start or the end of the segment of length `length` that begins at `value`.
        private static int Align(int value, int length, int start, int end, int tolerance)
        {
            if (Math.Abs(value - start) <= tolerance) return start;
            if (Math.Abs(value + length - end) <= tolerance) return end - length;
            return value;
        }

        // Moves `target` to `location` (desktop coordinates). The main display stays at (0,0):
        // when it is the one moved, the others move by the same amount in the opposite direction.
        public string MoveScreen(Screen target, Point location)
        {
            return ApplyMove(target, location, true);
        }

        // Validation only of a move (SDC_VALIDATE): nothing is applied.
        public string ValidateMove(Screen target, Point location)
        {
            return ApplyMove(target, location, false);
        }

        private string ApplyMove(Screen target, Point location, bool apply)
        {
            if (!target.Enabled)
            {
                return L.T("error.enableBeforeMove");
            }
            Point from = target.Bounds.Location;
            if (location == from)
            {
                return null;
            }

            DisplayConfigData cfg = DisplayConfigData.Query(Native.QdcOnlyActivePaths | Native.QdcVirtualModeAware);
            if (!MoveSource(cfg, from, location))
            {
                return L.T("error.notInConfig");
            }
            Point shift = target.IsPrimary ? location : Point.Empty;
            cfg.ShiftSources(shift);

            const uint baseFlags = Native.SdcUseSuppliedConfig | Native.SdcVirtualModeAware
                | Native.SdcAllowChanges;

            uint hr = cfg.Apply(baseFlags | Native.SdcValidate);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.validationRefused", DisplayConfigData.DescribeError(hr));
            }
            if (!apply)
            {
                return null;
            }
            hr = cfg.Apply(baseFlags | Native.SdcApply | Native.SdcSaveToDatabase);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.applyRefused", DisplayConfigData.DescribeError(hr));
            }

            // The snapshot is indexed by position: it follows the same move.
            if (this._baseline != null)
            {
                MoveSource(this._baseline, from, location);
                this._baseline.ShiftSources(shift);
            }
            this.Refresh();
            return null;
        }

        private static bool MoveSource(DisplayConfigData cfg, Point from, Point to)
        {
            bool found = false;
            for (int m = 0; m < cfg.ModeCount; m++)
            {
                if (cfg.ModeInfoType(m) != Native.ModeTypeSource || cfg.SourcePosition(m) != from) continue;
                cfg.SetSourcePosition(m, to);
                found = true;
            }
            return found;
        }

        // Turns on a dark display missing from the snapshot: a free path to its output is added to
        // the active configuration, Windows chooses its mode and position (SDC_ALLOW_CHANGES).
        private string EnableDetached(Screen target, bool apply)
        {
            DisplayConfigData active = DisplayConfigData.Query(Native.QdcOnlyActivePaths | Native.QdcVirtualModeAware);
            DisplayConfigData all = DisplayConfigData.Query(Native.QdcAllPaths | Native.QdcVirtualModeAware);
            int path;
            if (!FindDetachedPaths(all, TargetKeys(active), SourceKeys(active)).TryGetValue(target.DetachedTarget, out path))
            {
                return L.T("error.unavailable");
            }
            DisplayConfigData cfg = active.WithActivatedPath(all, path);

            const uint baseFlags = Native.SdcUseSuppliedConfig | Native.SdcVirtualModeAware
                | Native.SdcAllowChanges;

            uint hr = cfg.Apply(baseFlags | Native.SdcValidate);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.validationRefused", DisplayConfigData.DescribeError(hr));
            }
            if (!apply)
            {
                return null;
            }

            hr = cfg.Apply(baseFlags | Native.SdcApply | Native.SdcSaveToDatabase);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.applyRefused", DisplayConfigData.DescribeError(hr));
            }

            this.Refresh();
            return null;
        }

        // For each available output outside `knownTargets`, an inactive path whose source is not
        // already used (output key -> path index in `all`).
        private static Dictionary<string, int> FindDetachedPaths(DisplayConfigData all,
            HashSet<string> knownTargets, HashSet<string> usedSources)
        {
            Dictionary<string, int> result = new Dictionary<string, int>();
            for (int i = 0; i < all.PathCount; i++)
            {
                if (all.PathIsActive(i) || !all.PathTargetAvailable(i)) continue;
                string target = all.PathTargetKey(i);
                if (knownTargets.Contains(target) || result.ContainsKey(target)) continue;
                if (usedSources.Contains(all.PathSourceKey(i))) continue;
                result[target] = i;
            }
            return result;
        }

        private static HashSet<string> TargetKeys(DisplayConfigData cfg)
        {
            HashSet<string> keys = new HashSet<string>();
            if (cfg == null) return keys;
            for (int i = 0; i < cfg.PathCount; i++)
            {
                if (cfg.PathIsActive(i)) keys.Add(cfg.PathTargetKey(i));
            }
            return keys;
        }

        private static HashSet<string> SourceKeys(DisplayConfigData cfg)
        {
            HashSet<string> keys = new HashSet<string>();
            for (int i = 0; i < cfg.PathCount; i++)
            {
                if (cfg.PathIsActive(i)) keys.Add(cfg.PathSourceKey(i));
            }
            return keys;
        }

        // `apply=false`: validation only (SDC_VALIDATE), the configuration is not modified.
        private string ApplyPathFlags(HashSet<int> activePaths, bool apply)
        {
            DisplayConfigData cfg = this._baseline.Clone();
            for (int i = 0; i < cfg.PathCount; i++)
            {
                if (!this._mappedPaths.Contains(i))
                {
                    continue; // path not tied to a known display: leave it alone
                }
                uint flags = cfg.PathFlags(i);
                if (activePaths.Contains(i))
                {
                    flags |= Native.PathActive;
                }
                else
                {
                    flags &= ~Native.PathActive;
                }
                cfg.SetPathFlags(i, flags);
            }

            // Windows requires an active display at (0,0). If the main display is turned off, the first
            // remaining one becomes main: the whole layout is shifted (and the reference too, so that
            // positions stay consistent with what will be shown).
            Point shift = Point.Empty;
            bool needShift = !HasActiveSourceAtOrigin(cfg);
            if (needShift)
            {
                shift = FirstActiveSourcePosition(cfg);
                cfg.ShiftSources(shift);
            }

            const uint baseFlags = Native.SdcUseSuppliedConfig | Native.SdcVirtualModeAware
                | Native.SdcAllowChanges;

            uint hr = cfg.Apply(baseFlags | Native.SdcValidate);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.validationRefused", DisplayConfigData.DescribeError(hr));
            }
            if (!apply)
            {
                return null; // validation only: stop here
            }

            hr = cfg.Apply(baseFlags | Native.SdcApply | Native.SdcSaveToDatabase);
            if (hr != Native.ErrorSuccess)
            {
                return L.T("error.applyRefused", DisplayConfigData.DescribeError(hr));
            }

            if (needShift)
            {
                this._baseline.ShiftSources(shift);
            }
            this.Refresh();
            return null;
        }

        private static bool HasActiveSourceAtOrigin(DisplayConfigData cfg)
        {
            for (int i = 0; i < cfg.PathCount; i++)
            {
                if (!cfg.PathIsActive(i)) continue;
                int sm = cfg.SourceModeIndex(i);
                if (sm != Native.InvalidModeIndex && sm < cfg.ModeCount
                    && cfg.ModeInfoType(sm) == Native.ModeTypeSource
                    && cfg.SourcePosition(sm) == Point.Empty)
                {
                    return true;
                }
            }
            return false;
        }

        private static Point FirstActiveSourcePosition(DisplayConfigData cfg)
        {
            for (int i = 0; i < cfg.PathCount; i++)
            {
                if (!cfg.PathIsActive(i)) continue;
                int sm = cfg.SourceModeIndex(i);
                if (sm != Native.InvalidModeIndex && sm < cfg.ModeCount
                    && cfg.ModeInfoType(sm) == Native.ModeTypeSource)
                {
                    return cfg.SourcePosition(sm);
                }
            }
            return Point.Empty;
        }

        // The position of a display on the desktop is that of its source mode (the "desktop image"
        // only describes the shown area, always starting at (0,0)).
        private static bool PathMatchesRect(DisplayConfigData cfg, int path, Rectangle rect)
        {
            int sm = cfg.SourceModeIndex(path);
            if (sm != Native.InvalidModeIndex && sm < cfg.ModeCount
                && cfg.ModeInfoType(sm) == Native.ModeTypeSource
                && cfg.SourcePosition(sm) == rect.Location)
            {
                return true;
            }
            return false;
        }

        // Groups the active snapshot paths by source position (clones share the position).
        private static Dictionary<Point, List<int>> BuildPathGroups(DisplayConfigData cfg)
        {
            Dictionary<Point, List<int>> groups = new Dictionary<Point, List<int>>();
            if (cfg == null)
            {
                return groups; // no snapshot yet (first Refresh)
            }
            for (int i = 0; i < cfg.PathCount; i++)
            {
                if (!cfg.PathIsActive(i)) continue;

                int sm = cfg.SourceModeIndex(i);
                if (sm == Native.InvalidModeIndex || sm >= cfg.ModeCount
                    || cfg.ModeInfoType(sm) != Native.ModeTypeSource)
                {
                    continue;
                }
                Point key = cfg.SourcePosition(sm);

                List<int> list;
                if (!groups.TryGetValue(key, out list))
                {
                    list = new List<int>();
                    groups[key] = list;
                }
                list.Add(i);
            }
            return groups;
        }

        private static int ParseDisplayNumber(string device)
        {
            const string prefix = "DISPLAY";
            int at = string.IsNullOrEmpty(device) ? -1 : device.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            int n;
            if (at >= 0 && int.TryParse(device.Substring(at + prefix.Length), out n))
            {
                return n;
            }
            return 0;
        }

        // Fallback when DisplayConfigGetDeviceInfo returns nothing: monitor description from
        // EnumDisplayDevicesW(\\.\DISPLAYn, j) (e.g. "Generic PnP Monitor").
        private static string MonitorFriendlyName(string monitorDevice)
        {
            DisplayDeviceW disp = new DisplayDeviceW();
            disp.cb = Marshal.SizeOf(typeof(DisplayDeviceW));
            if (Native.EnumDisplayDevicesW(monitorDevice, 0, ref disp, Native.EnumDisplayDevicesInitialized))
            {
                return disp.DeviceString;
            }
            return null;
        }

        private List<MonitorEntry> EnumerateMonitors()
        {
            List<MonitorEntry> list = new List<MonitorEntry>();
            Native.MonitorEnumProc cb = delegate(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data)
            {
                MonitorInfoEx info = new MonitorInfoEx();
                info.cb = Marshal.SizeOf(typeof(MonitorInfoEx));
                if (!Native.GetMonitorInfoW(hMonitor, ref info))
                {
                    return true;
                }
                MonitorEntry m = new MonitorEntry();
                m.Device = info.szDevice;
                m.Bounds = Rectangle.FromLTRB(info.rcMonitor.Left, info.rcMonitor.Top,
                    info.rcMonitor.Right, info.rcMonitor.Bottom);
                m.IsPrimary = (info.dwFlags & (int)Native.MonitorIsPrimary) != 0;
                list.Add(m);
                return true;
            };
            this._callback = cb;
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero);
            return list;
        }

        public static string DescribeWinError(uint hr)
        {
            return DisplayConfigData.DescribeError(hr);
        }
    }
}
