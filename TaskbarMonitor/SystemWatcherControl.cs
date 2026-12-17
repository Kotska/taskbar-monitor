using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

// control architecture

// Deskband
//      Options (class holding all options loaded from disk)
//      SystemWatcherControl(Options) (main control that displays graph and has context menu)
//      Settings dialog window (receives copy of options)
//          SystemWatcherControl(CopyOfOptions) (another instance for preview)        
namespace TaskbarMonitor
{
    public partial class SystemWatcherControl : UserControl
    {
        public bool SHOW_DEBUG = false;
        int taskbarHeight = 0;
        public delegate void SizeChangeHandler(Size size);
        public event SizeChangeHandler OnChangeSize;
        public Version Version { get; set; } = new Version(Properties.Resources.Version);
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Options Options { get; set; }

        private bool _previewMode = false;
        private ContextMenu _contextMenu = null;

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Monitor Monitor { get; private set; }
        public bool VerticalTaskbarMode
        {
            get; private set;
        }
        
        public bool PreviewMode
        {
            get
            {
                return _previewMode;
            }
            set
            {
                _previewMode = value;
                //this.ContextMenu = _previewMode ? null : _contextMenu;
            }
        }
        public int CountersCount
        {
            get
            {
                if (Monitor?.Counters == null) return 0;
                return Options.CounterOptions.Where(x => x.Value.Enabled == true).Count();
                //return Counters.Count;
            }
        }

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public IntPtr TaskbarHandle
        {
            get
            {
                return taskbarHandle;
            }
            set
            {
                taskbarHandle = value;
                if (Options != null && !PreviewMode)
                {
                    AdjustControlSize();
                    Invalidate();
                }
            }
        }

        public void RefreshLayout()
        {
            if (PreviewMode)
                return;
            AdjustControlSize();
            Invalidate();
        }

        private void UpdateDpiScale()
        {
            float newScale;
            if (PreviewMode)
            {
                // The preview box may have been scaled by WinForms when the settings form
                // moved between monitors; derive the preview scale from its scaled height (30 = 100%).
                newScale = this.Height > 0 ? this.Height / 30f : 1f;
            }
            else
            {
                int dpi = 0;
                if (taskbarHandle != IntPtr.Zero)
                    dpi = BLL.Win32Api.GetWindowDpi(taskbarHandle);
                if (dpi <= 0 && IsHandleCreated)
                    dpi = DeviceDpi;
                if (dpi <= 0)
                    dpi = 96;
                newScale = dpi / BaseDpi;
            }
            if (Math.Abs(newScale - dpiScale) > 0.001f)
            {
                dpiScale = newScale;
                UpdateFonts();
            }
        }

        private void UpdateFonts()
        {
            if (defaultTheme == null)
                return;

            // Theme font sizes are in points at 96 DPI. Create pixel-sized fonts ourselves
            // because Graphics.DpiX/Y can report the system DPI instead of the monitor DPI
            // (e.g. when double-buffered painting a control hosted in another monitor's taskbar).
            float titlePoints = Options != null && Options.FontSize > 0 ? Options.FontSize : defaultTheme.TitleSize;
            float counterPoints = Options != null && Options.FontSize > 0 ? Options.FontSize : defaultTheme.CurrentValueSize;
            float titlePixels = titlePoints * (BaseDpi / 72f) * dpiScale;
            float counterPixels = counterPoints * (BaseDpi / 72f) * dpiScale;

            fontTitle?.Dispose();
            fontCounter?.Dispose();
            fontTitle = new Font(defaultTheme.TitleFont, Math.Max(1f, titlePixels), defaultTheme.TitleFontStyle, GraphicsUnit.Pixel);
            fontCounter = new Font(defaultTheme.CurrentValueFont, Math.Max(1f, counterPixels), defaultTheme.CurrentValueFontStyle, GraphicsUnit.Pixel);
        }

        private int ScalePx(float value)
        {
            return (int)Math.Round(value * dpiScale);
        }

        private int GetHistoryWidth()
        {
            return ScalePx(Options.HistorySize);
        }

        private int GetCounterWidth()
        {
            return ScalePx(Options.HistorySize + 10);
        }
        
        System.Drawing.Font fontCounter;
        Font fontTitle;
        int lastSize = 30;
        bool mouseOver = false;
        private const float BaseDpi = 96f;
        private float dpiScale = 1f;
        private IntPtr taskbarHandle = IntPtr.Zero;
        public GraphTheme customTheme;
        GraphTheme darkTheme;
        GraphTheme lightTheme;

        GraphTheme defaultTheme;


        Deskband AssociatedDeskband = null;
        TaskbarManager sTask;

        public SystemWatcherControl(Monitor monitor, bool verticalMode = false, Deskband associatedDeskband = null)//CSDeskBand.CSDeskBandWin w, 
        {
            this.VerticalTaskbarMode = verticalMode;
            this.AssociatedDeskband = associatedDeskband;
            this.SetStyle(ControlStyles.EnableNotifyMessage, true);
            AttachMonitor(monitor);
        }
        public SystemWatcherControl()
            :this(null)
        {
        }

        public SystemWatcherControl(Monitor monitor)            
        {            
            AttachMonitor(monitor); 
        }

        public void AttachMonitor(Monitor monitor)
        {
            Disposed += OnDispose;
            this.DpiChangedAfterParent -= SystemWatcherControl_DpiChangedAfterParent;
            this.DpiChangedAfterParent += SystemWatcherControl_DpiChangedAfterParent;
            this.Monitor = monitor;
            if (this.Monitor != null)
            {                
                this.SetStyle(ControlStyles.EnableNotifyMessage, true);
                try
                {
                    Options opt = monitor.Options;
                    darkTheme = GraphTheme.DefaultDarkTheme();
                    lightTheme = GraphTheme.DefaultLightTheme();
                    customTheme = GraphTheme.ReadFromDisk();
                    opt.Upgrade(customTheme);

                    Initialize(opt);
                    this.BackColor = Color.Transparent;
                    monitor.OnMonitorUpdated += Monitor_OnMonitorUpdated;
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error loading SystemWatcherControl: {ex.Message}", Application.ProductName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void SystemWatcherControl_DpiChangedAfterParent(object sender, EventArgs e)
        {
            if (PreviewMode)
            {
                this.Invalidate();
                return;
            }
            if (Options != null)
            {
                AdjustControlSize();
                this.Invalidate();
            }
        }

        private void OnDispose(object sender, EventArgs e)
        {
            if(Monitor != null)
                Monitor.OnMonitorUpdated -= Monitor_OnMonitorUpdated;
            if(BLL.WindowsInformation.IsWindows11())
                StopMousePolling();
        }

        private void Monitor_OnMonitorUpdated()
        {
            if (Options != null && this.Options.ThemeType == Options.ThemeList.AUTOMATIC)
            {
                this.defaultTheme = GetTheme(this.Options);
            }

            this.Invalidate();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if(sTask != null)
                sTask.RemoveControls();
            base.OnHandleDestroyed(e);
        }

        private GraphTheme GetTheme(Options opt)
        {
            GraphTheme theme = darkTheme;

            if (opt.ThemeType == Options.ThemeList.LIGHT)
            {
                theme = lightTheme;
            }
            else if (opt.ThemeType == Options.ThemeList.CUSTOM)
            {
                customTheme = GraphTheme.ReadFromDisk();
                opt.Upgrade(customTheme);
                theme = customTheme;
            }
            else if (opt.ThemeType == Options.ThemeList.AUTOMATIC)
            {
                // Try to detect Windows app mode (light/dark) from registry
                bool? isLightTheme = null;
                try
                {
                    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                        @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        if (key != null)
                        {
                            object regValue = key.GetValue("SystemUsesLightTheme");
                            if (regValue != null)
                            {
                                isLightTheme = ((int)regValue) > 0;
                            }
                            else
                            {
                                regValue = key.GetValue("AppsUseLightTheme");
                                if (regValue != null)
                                {
                                    isLightTheme = ((int)regValue) > 0;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore registry errors, fallback to color detection
                }

                if (isLightTheme.HasValue)
                {
                    theme = isLightTheme.Value ? lightTheme : darkTheme;
                }
                else
                {
                    // Sample several points along the taskbar and average their luminance
                    var taskbarRect = BLL.Win32Api.GetTaskbarPosition();
                    int sampleCount = 5;
                    double totalLuminance = 0;
                    for (int i = 0; i < sampleCount; i++)
                    {
                        int x, y;
                        if (taskbarRect.Width > taskbarRect.Height)
                        {
                            // Horizontal taskbar (bottom or top)
                            x = taskbarRect.Left + (i * taskbarRect.Width) / (sampleCount - 1);
                            y = taskbarRect.Top + taskbarRect.Height / 2;
                        }
                        else
                        {
                            // Vertical taskbar (left or right)
                            x = taskbarRect.Left + taskbarRect.Width / 2;
                            y = taskbarRect.Top + (i * taskbarRect.Height) / (sampleCount - 1);
                        }
                        Color color = BLL.Win32Api.GetColourAt(new Point(x, y));
                        double luminance = 0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B;
                        totalLuminance += luminance;
                    }
                    double avgLuminance = totalLuminance / sampleCount;
                    theme = avgLuminance > 128 ? lightTheme : darkTheme;
                }
            }
            return theme;
        }



        public bool IsCustomTheme()
        {
            return GraphTheme.IsCustom(this.defaultTheme);
        }
        public void ApplyOptions(Options Options)
        {            
            ApplyOptions(Options, GetTheme(Options));
        }

        public void ApplyOptions(Options Options, GraphTheme theme)
        {
            this.Monitor.UpdateOptions(Options);            
            this.Options = Options;
            this.defaultTheme = theme;

            UpdateDpiScale();
            UpdateFonts();

            if (!PreviewMode)
            {
                _contextMenu = new ContextMenu();
                _contextMenu.MenuItems.Add(new MenuItem("Settings...", MenuItem_Settings_onClick));
                _contextMenu.MenuItems.Add(new MenuItem("Open Task Manager...", (e, a) =>
                {
                    if (System.IO.File.Exists(Environment.SystemDirectory + @"\taskmgr.exe"))
                        System.Diagnostics.Process.Start(Environment.SystemDirectory + @"\taskmgr.exe");
                    else
                        System.Diagnostics.Process.Start(@"taskmgr.exe");
                }));
                _contextMenu.MenuItems.Add(new MenuItem("Open Resource Monitor...", (e, a) =>
                {
                    System.Diagnostics.Process.Start("resmon.exe");
                }));
                _contextMenu.MenuItems.Add(new MenuItem(String.Format("About taskbar-monitor (v{0})...", Version.ToString(3)), MenuItem_About_onClick));
                this.ContextMenu = _contextMenu;

                this.BackColor = Color.Transparent;
            }
            else
            {
                this.ContextMenu = null;

                var pos = BLL.Win32Api.GetTaskbarPosition();
                Color taskBarColour = BLL.Win32Api.GetColourAt(new Point(pos.Location.X + 1, pos.Location.Y + 1));
                this.BackColor = taskBarColour;
            }
            
            AdjustControlSize();
            //UpdateGraphs();
            this.Invalidate();

        }
        private void Initialize(Options opt)
        {

            var theme = GetTheme(opt);

           
            
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            SetStyle(ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.DoubleBuffer, true);
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.UserPaint, true);
            SetStyle(ControlStyles.Opaque, true);
            
            ApplyOptions(opt, theme);
            //Initialize();

            InitializeComponent();
            AdjustControlSize();
            if (BLL.WindowsInformation.IsWindows11())
                StartMousePolling();
            //BLL.Win32Api.SetWindowPos(this.Handle, new IntPtr(0), this.Left, this.Top, this.Width, this.Height, 0);

        }

        private void AdjustControlSize()
        {
            if (PreviewMode)
                return;

            UpdateDpiScale();

            int taskbarWidth;
            int taskbarHeightLocal;
            GetTaskbarSize(out taskbarWidth, out taskbarHeightLocal);
            taskbarHeight = taskbarHeightLocal;

            // taskbar not being shown
            if(taskbarWidth == 0 && taskbarHeight == 0)
            {
                return;
            }
            int minimumHeight = taskbarHeight;
            int minimumTaskbarSize = ScalePx(20);
            if (minimumHeight < minimumTaskbarSize)
                minimumHeight = minimumTaskbarSize;

            if (taskbarWidth > 0 && taskbarHeight == 0)
                VerticalTaskbarMode = true;
            else if (taskbarWidth == 0 && taskbarHeight > 0)
                VerticalTaskbarMode = false;

            int counterSize = GetCounterWidth();
            int counterGap = counterSize - GetHistoryWidth();
            int controlWidth = counterSize * CountersCount;
            int controlHeight = minimumHeight;

            if (VerticalTaskbarMode && taskbarWidth < controlWidth)
            {
                int countersPerLine = Math.Max(1, Convert.ToInt32(Math.Floor((float)taskbarWidth / (float)counterSize)));
                controlWidth = counterSize * countersPerLine;
                controlHeight = Convert.ToInt32(Math.Ceiling((float)CountersCount / (float)countersPerLine)) * (ScalePx(30) + counterGap);
            }
            if (VerticalTaskbarMode)
            {
                int margin = ScalePx(5);
                this.Left = margin;
                controlWidth = controlWidth - margin;
            }
            else 
            { 
                this.Top = ScalePx(1);
                controlHeight = controlHeight - ScalePx(2);
            }
            if (controlWidth < 1)
                controlWidth = 1;
            if (controlHeight < 1)
                controlHeight = 1;
            if (this.Size.Width != controlWidth || this.Size.Height != controlHeight)
            {
                this.Size = new Size(controlWidth, controlHeight);
                if (OnChangeSize != null)
                    OnChangeSize(new Size(controlWidth, controlHeight));
            }
        }

        private void GetTaskbarSize(out int taskbarWidth, out int taskbarHeight)
        {
            taskbarWidth = 0;
            taskbarHeight = 0;

            IntPtr handle = taskbarHandle;
            if (handle == IntPtr.Zero && AssociatedDeskband == null && IsHandleCreated)
            {
                IntPtr parent = BLL.Win32Api.GetParent(this.Handle);
                if (parent != IntPtr.Zero)
                    handle = parent;
            }

            if (handle != IntPtr.Zero)
            {
                var taskbarRect = BLL.Win32Api.GetWindowSize(handle);
                if (taskbarRect.Width <= 0 || taskbarRect.Height <= 0)
                    return;

                if (taskbarRect.Width >= taskbarRect.Height)
                    taskbarHeight = taskbarRect.Height; // horizontal taskbar (bottom/top)
                else
                    taskbarWidth = taskbarRect.Width; // vertical taskbar (left/right)
                return;
            }

            // Windows 10 deskband / legacy path: use the primary monitor's taskbar
            taskbarWidth = Screen.PrimaryScreen.Bounds.Width - Screen.PrimaryScreen.WorkingArea.Width;
            taskbarHeight = Screen.PrimaryScreen.Bounds.Height - Screen.PrimaryScreen.WorkingArea.Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UpdateDpiScale();
            var maximumHeight = VerticalTaskbarMode ? ScalePx(30) : this.Height;
            int historyWidth = Options != null ? GetHistoryWidth() : 0;
            int counterWidth = Options != null ? GetCounterWidth() : 0;
            int counterGap = counterWidth - historyWidth;
            int textOffset = ScalePx(1);

            int graphPosition = 0;
            int graphPositionY = 0;


            System.Drawing.Graphics formGraphics = e.Graphics;// this.CreateGraphics();            
            formGraphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit;

            //formGraphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;//AntiAliasGridFit;
            formGraphics.Clear(Color.Transparent);
            if (SHOW_DEBUG)
            {
                using (SolidBrush BrushText = new SolidBrush(defaultTheme.TextColor))
                {
                    formGraphics.DrawString($"w: {this.Width}, h: {this.Height}", fontCounter, BrushText, new RectangleF(2, 2, 400, 100), new StringFormat());
                    formGraphics.DrawString($"tb h: {this.taskbarHeight}", fontCounter, BrushText, new RectangleF(2, 10, 400, 100), new StringFormat());

                    if (this.AssociatedDeskband != null)
                    {
                        formGraphics.DrawString($"db w: {this.AssociatedDeskband.Size.Width}, h: {this.AssociatedDeskband.Size.Height}", fontCounter, BrushText, new RectangleF(70, 2, 400, 100), new StringFormat());
                        formGraphics.DrawString($"tb h: {this.AssociatedDeskband.TaskbarInfo.Size.Height}", fontCounter, BrushText, new RectangleF(70, 10, 400, 100), new StringFormat());

                        formGraphics.DrawString($"min w: {this.AssociatedDeskband.Options.MinHorizontalSize.Width}, h: {this.AssociatedDeskband.Options.MinHorizontalSize.Height}", fontCounter, BrushText, new RectangleF(150, 2, 400, 100), new StringFormat());
                    }
                    using (Pen pen = new Pen(BrushText))
                    {
                        formGraphics.DrawRectangle(pen, new Rectangle(0, 0, this.Width - 1, this.Height - 1));
                    }
                }
            }
            else
            {
                if (Options == null)
                {
                    base.OnPaint(e);
                    return;
                }
                foreach (var pair in Options.CounterOptions.Where(x => x.Value.Enabled == true).OrderBy(x => x.Value.Order))
                {
                    var name = pair.Key;
                    var opt = pair.Value;
                    var ct = Monitor.Counters.Where(x => x.GetName() == name).SingleOrDefault();
                    if (ct == null) continue;

                    var infos = ct.Infos;
                    //var opt = Options.CounterOptions[ct.GetName()];
                    //if (!opt.Enabled) continue;
                    var showCurrentValue = !opt.CurrentValueAsSummary &&
                        (opt.ShowCurrentValue == CounterOptions.DisplayType.SHOW || (opt.ShowCurrentValue == CounterOptions.DisplayType.HOVER && mouseOver));

                    lock (ct.ThreadLock)
                    {
                        if (infos.Count == 0)
                            continue;

                        if (ct.GetCounterType() == TaskbarMonitor.Counters.ICounter.CounterType.SINGLE)
                        {
                            var info = infos[0];
                            drawGraph(formGraphics, graphPosition, 0 + graphPositionY, maximumHeight, false, info, defaultTheme, opt);

                        }
                        else if (ct.GetCounterType() == TaskbarMonitor.Counters.ICounter.CounterType.MIRRORED)
                        {


                            for (int z = 0; z < infos.Count; z++)
                            {
                                var info = opt.InvertOrder ? infos[infos.Count - 1 - z] : infos[z];
                                drawGraph(formGraphics, graphPosition, z * (maximumHeight / 2) + graphPositionY, maximumHeight / 2, z == 1, info, defaultTheme, opt);
                            }


                        }
                        else if (ct.GetCounterType() == TaskbarMonitor.Counters.ICounter.CounterType.STACKED)
                        {
                            drawStackedGraph(formGraphics, graphPosition, 0 + graphPositionY, maximumHeight, opt.InvertOrder, infos, defaultTheme, opt);


                        }
                    }

                    var sizeTitle = formGraphics.MeasureString(ct.GetLabel(), fontTitle);
                    Dictionary<CounterOptions.DisplayPosition, float> positions = new Dictionary<CounterOptions.DisplayPosition, float>();

                    positions.Add(CounterOptions.DisplayPosition.MIDDLE, (maximumHeight / 2 - sizeTitle.Height / 2) + textOffset + graphPositionY);
                    positions.Add(CounterOptions.DisplayPosition.TOP, graphPositionY);
                    positions.Add(CounterOptions.DisplayPosition.BOTTOM, (maximumHeight - sizeTitle.Height + textOffset) + graphPositionY);

                    CounterOptions.DisplayPosition? usedPosition = null;
                    if (opt.ShowTitle == CounterOptions.DisplayType.SHOW
                     || opt.ShowTitle == CounterOptions.DisplayType.HOVER)
                    {

                        usedPosition = opt.TitlePosition;
                        var titleShadow = defaultTheme.TitleShadowColor;
                        var titleColor = defaultTheme.TitleColor;
                        
                        if (opt.ShowTitle == CounterOptions.DisplayType.HOVER && mouseOver)
                        {                            
                            //titleShadow = Color.FromArgb(40, titleShadow.R, titleShadow.G, titleShadow.B);
                        }
                        

                        System.Drawing.SolidBrush brushShadow = new System.Drawing.SolidBrush(titleShadow);
                        System.Drawing.SolidBrush brushTitle = new System.Drawing.SolidBrush(titleColor);

                        /*if (
                            (opt.ShowTitleShadowOnHover && opt.ShowTitle == CounterOptions.DisplayType.HOVER && !mouseOver)
                            || (opt.ShowTitle == CounterOptions.DisplayType.HOVER && mouseOver)
                            || opt.ShowTitle == CounterOptions.DisplayType.SHOW
                           )
                        {*/
                            // show shadow only on SHOW, or (HOVER and mouseover) or (HOVER and !mousever and showTitleShadow)
                            if ((opt.ShowTitle == CounterOptions.DisplayType.HOVER && opt.ShowTitleShadowOnHover) || mouseOver)
                            {
                            int offset = (mouseOver ? textOffset : 0);
                               formGraphics.DrawString(ct.GetLabel(), fontTitle, brushShadow, new RectangleF(graphPosition + (historyWidth / 2) - (sizeTitle.Width / 2) + offset, positions[opt.TitlePosition] + offset, sizeTitle.Width, maximumHeight), new StringFormat());
                            }
                            // show title only on SHOW, or (HOVER and mouseover)
                            if ((opt.ShowTitle == CounterOptions.DisplayType.HOVER && mouseOver) || opt.ShowTitle == CounterOptions.DisplayType.SHOW)
                            {
                                formGraphics.DrawString(ct.GetLabel(), fontTitle, brushTitle, new RectangleF(graphPosition + (historyWidth / 2) - (sizeTitle.Width / 2), positions[opt.TitlePosition], sizeTitle.Width, maximumHeight), new StringFormat());
                            }
                        //}
                        

                        brushShadow.Dispose();
                        brushTitle.Dispose();
                    }

                    if (opt.ShowCurrentValue == CounterOptions.DisplayType.SHOW
                     || opt.ShowCurrentValue == CounterOptions.DisplayType.HOVER)
                    {
                        Dictionary<CounterOptions.DisplayPosition, string> texts = new Dictionary<CounterOptions.DisplayPosition, string>();

                        if (opt.CurrentValueAsSummary || infos.Count > 2)
                        {
                            texts.Add(opt.SummaryPosition, ct.InfoSummary.CurrentStringValue);

                        }
                        else
                        {
                            List<CounterOptions.DisplayPosition> positionsAvailable = new List<CounterOptions.DisplayPosition> { CounterOptions.DisplayPosition.TOP, CounterOptions.DisplayPosition.MIDDLE, CounterOptions.DisplayPosition.BOTTOM };
                            if (usedPosition.HasValue)
                                positionsAvailable.Remove(usedPosition.Value);
                            var showName = infos.Count > 1;
                            for (int i = 0; i < infos.Count && i < 2; i++)
                            {
                                texts.Add(positionsAvailable[i], (showName ? infos[i].Name + " " : "") + infos[i].CurrentStringValue);
                            }
                        }
                        foreach (var item in texts)
                        {
                            string text = item.Value;

                            var sizeString = formGraphics.MeasureString(text, fontCounter);
                            float ypos = positions[item.Key];

                            var textShadow = defaultTheme.TextShadowColor;
                            var textColor = defaultTheme.TextColor;

                            if (opt.ShowCurrentValue == CounterOptions.DisplayType.HOVER && mouseOver)
                            {
                                //textShadow = Color.FromArgb(40, textShadow.R, textShadow.G, textShadow.B);
                            }

                            SolidBrush BrushText = new SolidBrush(textColor);
                            SolidBrush BrushTextShadow = new SolidBrush(textShadow);

                            /*if (
                            (opt.ShowCurrentValueShadowOnHover && opt.ShowCurrentValue == CounterOptions.DisplayType.HOVER && !mouseOver)
                            || (opt.ShowCurrentValue == CounterOptions.DisplayType.HOVER && mouseOver)
                            || opt.ShowCurrentValue == CounterOptions.DisplayType.SHOW
                           )
                            {*/
                            if ((opt.ShowCurrentValue == CounterOptions.DisplayType.HOVER && opt.ShowCurrentValueShadowOnHover) || mouseOver)
                            {
                                int offset = (mouseOver ? textOffset : 0);
                                formGraphics.DrawString(text, fontCounter, BrushTextShadow, new RectangleF(graphPosition + (historyWidth / 2) - (sizeString.Width / 2) + offset, ypos + offset, sizeString.Width, maximumHeight), new StringFormat());
                            }
                            if ((opt.ShowCurrentValue == CounterOptions.DisplayType.HOVER && mouseOver) || opt.ShowCurrentValue == CounterOptions.DisplayType.SHOW)
                            { 
                                formGraphics.DrawString(text, fontCounter, BrushText, new RectangleF(graphPosition + (historyWidth / 2) - (sizeString.Width / 2), ypos, sizeString.Width, maximumHeight), new StringFormat());
                            }
                            //}
                            BrushText.Dispose();
                            BrushTextShadow.Dispose();
                        }
                    }


                    graphPosition += counterWidth;
                    if (VerticalTaskbarMode && graphPosition >= this.Size.Width)
                    {
                        graphPosition = 0;
                        graphPositionY += (maximumHeight + counterGap);
                    }

                }
            }

            AdjustControlSize();
            base.OnPaint(e);
        }
         
        private void drawGraph(System.Drawing.Graphics formGraphics, int x, int y, int maxH, bool invertido, TaskbarMonitor.Counters.CounterInfo info, GraphTheme theme, CounterOptions opt)
        {
            if (info.MaximumValue == 0) return;
            var pos = maxH - ((info.CurrentValue * maxH) / info.MaximumValue);
            if (pos > Int32.MaxValue) pos = Int32.MaxValue;
            int posInt = Convert.ToInt32(Math.Round(pos)) + y;

            var height = (info.CurrentValue * maxH) / info.MaximumValue;
            if (height > Int32.MaxValue) height = Int32.MaxValue;
            int heightInt = Convert.ToInt32(Math.Round(height));

            int historyWidth = GetHistoryWidth();
            int barWidth = Math.Max(1, ScalePx(4));
            using (SolidBrush BrushBar = new SolidBrush(theme.BarColor))
            {
                if (invertido)
                    formGraphics.FillRectangle(BrushBar, new Rectangle(x + historyWidth, maxH, barWidth, heightInt));
                else
                    formGraphics.FillRectangle(BrushBar, new Rectangle(x + historyWidth, posInt, barWidth, heightInt));
            }

            var initialGraphPosition = x + historyWidth - (int)Math.Round(info.History.Count * dpiScale);
            Point[] points = new Point[info.History.Count + 2];
            int i = 0;
            int inverter = invertido ? -1 : 1;
            foreach (var item in info.History)
            {
                var heightItem = (item * maxH) / info.MaximumValue;
                if (heightItem > Int32.MaxValue) height = Int32.MaxValue;
                var convertido = Convert.ToInt32(Math.Round(heightItem));
                int pointX = initialGraphPosition + (int)Math.Round(i * dpiScale);

                if (invertido)
                    points[i] = new Point(pointX, 0 + convertido + y);
                else
                    points[i] = new Point(pointX, maxH - convertido + y);
                i++;
            }
            int closingX = initialGraphPosition + (int)Math.Round(i * dpiScale);
            if (invertido)
            {
                points[i] = new Point(closingX, 0 + y);
                points[i + 1] = new Point(initialGraphPosition, 0 + y);
            }
            else
            {
                points[i] = new Point(closingX, maxH + y);
                points[i + 1] = new Point(initialGraphPosition, maxH + y);
            }
            using (SolidBrush BrushGraph = new SolidBrush(theme.getNthColor(2, invertido ? 1 : 0)))
            {
                formGraphics.FillPolygon(BrushGraph, points);
            }

        }

        private void drawStackedGraph(System.Drawing.Graphics formGraphics, int x, int y, int maxH, bool invertido, List<TaskbarMonitor.Counters.CounterInfo> infos, GraphTheme theme, CounterOptions opt)
        {
            float absMax = 0;
            List<float> lastValue = new List<float>();

            // accumulate values for stacked effect
            List<List<float>> values = new List<List<float>>();
            foreach (var info in infos.AsEnumerable().Reverse())
            {
                absMax += info.MaximumValue;
                var value = new List<float>();
                int z = 0;
                foreach (var item in info.History)
                {
                    value.Add(item + (lastValue.Count > 0 ? lastValue.ElementAt(z) : 0));
                    z++;
                }
                values.Add(value);
                lastValue = value;
            }
            var historySize = values.Count > 0 ? values[0].Count : 0;
            // now we draw it

            var colors = theme.GetColorGradient(theme.StackedColors[0], theme.StackedColors[1], values.Count);
            int w = 0;
            if (!invertido)
                values.Reverse();
            foreach (var info in values)
            {
                float currentValue = info.Count > 0 ? info.Last() : 0;
                var pos = maxH - ((currentValue * maxH) / absMax);
                if (pos > Int32.MaxValue) pos = Int32.MaxValue;
                int posInt = Convert.ToInt32(Math.Round(pos)) + y;

                var height = (currentValue * maxH) / absMax;
                if (height > Int32.MaxValue) height = Int32.MaxValue;
                int heightInt = Convert.ToInt32(Math.Round(height));

                int historyWidth = GetHistoryWidth();
                int barWidth = Math.Max(1, ScalePx(4));
                SolidBrush BrushBar = new SolidBrush(theme.BarColor);
                formGraphics.FillRectangle(BrushBar, new Rectangle(x + historyWidth, posInt, barWidth, heightInt));
                BrushBar.Dispose();

                int i = 0;
                var initialGraphPosition = x + historyWidth - (int)Math.Round(historySize * dpiScale);
                Point[] points = new Point[historySize + 2];
                foreach (var item in info)
                {
                    var heightItem = (item * maxH) / absMax;
                    if (heightItem > Int32.MaxValue) heightItem = Int32.MaxValue;
                    var convertido = Convert.ToInt32(Math.Round(heightItem));

                    points[i] = new Point(initialGraphPosition + (int)Math.Round(i * dpiScale), maxH - convertido + y);
                    i++;
                }
                points[i] = new Point(initialGraphPosition + (int)Math.Round(i * dpiScale), maxH + y);
                points[i + 1] = new Point(initialGraphPosition, maxH + y);

                Brush brush = new SolidBrush(colors.ElementAt(w));
                w++;
                formGraphics.FillPolygon(brush, points);
                brush.Dispose();


            }
        }

        private void SystemWatcherControl_MouseEnter(object sender, EventArgs e)
        {
            mouseOver = true;

            this.Invalidate();
        }

        private void SystemWatcherControl_MouseLeave(object sender, EventArgs e)
        {
            mouseOver = false;
            this.Invalidate();
        }
        private System.Windows.Forms.Timer mousePollTimer;
        private bool lastMouseOver = false;

        private void StartMousePolling()
        {
            mousePollTimer = new System.Windows.Forms.Timer();
            mousePollTimer.Interval = 50; // ms
            mousePollTimer.Tick += MousePollTimer_Tick;
            mousePollTimer.Start();
        }

        private void StopMousePolling()
        {
            if (mousePollTimer != null)
            {
                mousePollTimer.Stop();
                mousePollTimer.Tick -= MousePollTimer_Tick;
                mousePollTimer.Dispose();
                mousePollTimer = null;
            }
        }

        private void MousePollTimer_Tick(object sender, EventArgs e)
        {
            var cursorPos = Cursor.Position;
            if (this.Disposing || this.IsDisposed) return;
            var clientRect = this.RectangleToScreen(this.ClientRectangle);
            bool isOver = clientRect.Contains(cursorPos);

            if (isOver && !lastMouseOver)
            {
                lastMouseOver = true;
                SystemWatcherControl_MouseEnter(this, EventArgs.Empty);
            }
            else if (!isOver && lastMouseOver)
            {
                lastMouseOver = false;
                SystemWatcherControl_MouseLeave(this, EventArgs.Empty);
            }
        }
        protected override void WndProc(ref Message m)
        {            
            base.WndProc(ref m);
        }

        private void OpenSettings(int activeIndex = 0)
        {
            var qtd = Application.OpenForms.OfType<OptionForm>();
            OptionForm optForm = null;
            if (qtd.Count() == 0)
            {
                optForm = new OptionForm(this.Options, this.customTheme, this.Version, TaskbarManager.GetInstance());
                optForm.Show();
            }
            else
            {
                optForm = qtd.First();
                optForm.Focus();
            }
            optForm.OpenTab(activeIndex);
        }
        private void MenuItem_Settings_onClick(object sender, EventArgs e)
        {
            OpenSettings();
        }
        private void MenuItem_About_onClick(object sender, EventArgs e)
        {
            OpenSettings(3);

        }

        protected override void OnParentBackColorChanged(EventArgs e)
        {
            this.Invalidate();
            base.OnParentBackColorChanged(e);
        }

        private void SystemWatcherControl_DoubleClick(object sender, EventArgs e)
        {
#if(DEBUG)
            SHOW_DEBUG = !SHOW_DEBUG;
            this.Invalidate();
#endif
        }
        protected override void OnNotifyMessage(Message m)
        {
            base.OnNotifyMessage(m);
        }
    }




}
