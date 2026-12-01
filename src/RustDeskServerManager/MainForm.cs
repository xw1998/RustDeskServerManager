using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace RustDeskServerManager;

internal sealed class MainForm : Form
{
    private readonly AppConfig _cfg = AppConfig.Load();
    private readonly ServerController _server = new();

    private readonly TextBox _txtHost = new();
    private readonly NumericUpDown _numIdPort = new();
    private readonly NumericUpDown _numRelayPort = new();
    private readonly TextBox _txtKey = new();
    private readonly Label _lblHbbs = new();
    private readonly Label _lblHbbr = new();
    private readonly Label _lblService = new();
    private readonly Label _lblHeaderState = new();
    private readonly CheckBox _chkAutoStart = new();
    private readonly CheckBox _chkTray = new();
    private readonly Button _btnStart = new();
    private readonly Button _btnStop = new();
    private readonly Button _btnClean = new();
    private readonly RichTextBox _txtClient = new();
    private readonly TextBox _txtLog = new();
    private readonly CheckBox _chkAutoScroll = new();
    private readonly DataGridView _grid = new();
    private readonly Label _lblDevices = new();
    private readonly Timer _timer = new() { Interval = 1000 };
    private readonly NotifyIcon _tray;
    private readonly System.Threading.EventWaitHandle? _activate;
    private bool _loaded;
    private DateTime _startedAt = DateTime.MinValue;
    private bool _portHintShown;
    private bool _reallyExit;
    private bool _pendingPortAlert;

    public MainForm(System.Threading.EventWaitHandle? activate = null)
    {
        _activate = activate;
        Text = $"RustDesk 自建服务器 · 一键部署 v{AppPaths.Version}";
        StartPosition = FormStartPosition.Manual;
        Size = new Size(1010, 740);
        MinimumSize = new Size(640, 460);
        Font = new Font("Microsoft YaHei UI", 9F);
        // 本界面用绝对像素布局，按 DPI 缩放即可，不要用字体比例自动缩放（会整体缩到 0.8）
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        BackColor = Color.FromArgb(245, 247, 250);

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Visible = true,
            Text = "RustDesk 自建服务器"
        };
        _tray.DoubleClick += (_, _) => RestoreFromTray();
        _tray.ContextMenuStrip = BuildTrayMenu();

        // 再次双击 exe 时，第二个实例只会 Set 这个事件，由这里把窗口叫出来
        if (_activate != null)
        {
            var th = new System.Threading.Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        if (!_activate.WaitOne()) continue;
                    }
                    catch { return; }
                    SafeUi(() =>
                    {
                        if (IsDisposed) return;
                        Show();
                        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                        Activate();
                        BringToFront();
                    });
                }
            })
            { IsBackground = true };
            th.Start();
        }

        // 注意：Dock 的布局顺序与 z-order 相反，最后一个加入的最先占位。
        // 让 Tab(填充) 先加、状态栏次之、头部最后，避免头部盖住选项卡标签。
        Controls.Add(BuildTabs());
        Controls.Add(BuildStatusBar());
        Controls.Add(BuildHeader());

        _server.LogReceived += OnLog;
        _server.StatusChanged += () => SafeUi(RefreshState);
        _timer.Tick += (_, _) => RefreshState();
        _timer.Start();

        Load += OnFirstLoad;
        Shown += (_, _) => FitToScreen();
        FormClosing += OnClosing;
    }

    // ---------------- 头部 ----------------

    private Control BuildHeader()
    {
        // 头部用布局容器，不写死像素：不同分辨率 / 缩放比例下都不会把标题挤掉
        var panel = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.FromArgb(18, 26, 40),
            Padding = new Padding(20, 10, 20, 10)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.Transparent,
            Margin = new Padding(0)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var texts = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };
        var title = new Label
        {
            Text = "RustDesk 自建服务器",
            ForeColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold),
            AutoSize = true,
            Margin = new Padding(0)
        };
        var sub = new Label
        {
            Text = "hbbs + hbbr 单文件图形化部署 · 自托管 ID/中继服务",
            ForeColor = Color.FromArgb(150, 165, 190),
            AutoSize = true,
            Margin = new Padding(2, 0, 0, 0)
        };
        texts.Controls.Add(title);
        texts.Controls.Add(sub);

        _lblHeaderState.Text = "● 已停止";
        _lblHeaderState.ForeColor = Color.FromArgb(255, 120, 110);
        _lblHeaderState.Font = new Font("Microsoft YaHei UI", 11F, FontStyle.Bold);
        _lblHeaderState.AutoSize = true;
        _lblHeaderState.Anchor = AnchorStyles.Right;
        _lblHeaderState.TextAlign = ContentAlignment.MiddleRight;
        _lblHeaderState.Margin = new Padding(12, 0, 0, 0);

        layout.Controls.Add(texts, 0, 0);
        layout.Controls.Add(_lblHeaderState, 1, 0);
        panel.Controls.Add(layout);
        return panel;
    }

    // ---------------- 选项卡 ----------------

    private Control BuildTabs()
    {
        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Padding = new Point(16, 6)
        };
        tabs.TabPages.Add(BuildServerPage());
        tabs.TabPages.Add(BuildClientPage());
        tabs.TabPages.Add(BuildDevicePage());
        tabs.TabPages.Add(BuildLogPage());
        tabs.TabPages.Add(BuildHelpPage());
        return tabs;
    }

    private TabPage NewPage(string text)
    {
        return new TabPage(text) { BackColor = Color.FromArgb(245, 247, 250), Padding = new Padding(8) };
    }

    private TabPage BuildServerPage()
    {
        var page = NewPage("① 服务端");
        // 内容按“内容高度”排布，外层 AutoScroll：小屏/高缩放下滚一下就能看到并点到所有按钮
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = page.BackColor };
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(4),
            MinimumSize = new Size(720, 0)
        };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 196));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 92));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 124));

        // 网络
        var gbNet = new GroupBox { Text = " 服务器地址与端口 ", Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 8) };
        var net = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 };
        net.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 86));
        net.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        net.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        net.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));

        _txtHost.Dock = DockStyle.Fill;
        _txtHost.Margin = new Padding(0, 4, 8, 8);
        var btnDetect = new Button { Text = "自动检测公网 IP", Dock = DockStyle.Fill, Height = 30, Margin = new Padding(0, 4, 0, 8) };
        btnDetect.Click += async (_, _) => await DetectIpAsync();

        _numIdPort.Minimum = 1024; _numIdPort.Maximum = 65000; _numIdPort.Dock = DockStyle.Fill; _numIdPort.Margin = new Padding(0, 4, 8, 8);
        _numRelayPort.Minimum = 1024; _numRelayPort.Maximum = 65000; _numRelayPort.Dock = DockStyle.Fill; _numRelayPort.Margin = new Padding(0, 4, 8, 8);

        net.Controls.Add(new Label { Text = "公网地址", AutoSize = true, Margin = new Padding(0, 8, 0, 0) }, 0, 0);
        net.Controls.Add(_txtHost, 1, 0);
        net.SetColumnSpan(_txtHost, 2);
        net.Controls.Add(btnDetect, 3, 0);

        net.Controls.Add(new Label { Text = "ID 端口", AutoSize = true, Margin = new Padding(0, 8, 0, 0) }, 0, 1);
        net.Controls.Add(_numIdPort, 1, 1);
        net.Controls.Add(new Label { Text = "中继端口", AutoSize = true, Margin = new Padding(8, 8, 0, 0) }, 2, 1);
        net.Controls.Add(_numRelayPort, 3, 1);

        var fwBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, Height = 32 };
        var btnFw = new Button { Text = "一键放行防火墙端口", Width = 160, Height = 28, Margin = new Padding(0, 2, 8, 2) };
        btnFw.Click += (_, _) => ApplyFirewall();
        var btnAdmin = new Button { Text = "以管理员身份重启", Width = 140, Height = 28, Margin = new Padding(0, 2, 8, 2) };
        btnAdmin.Click += (_, _) => RelaunchAsAdmin();
        var btnCheck = new Button { Text = "端口自检", Width = 100, Height = 28, Margin = new Padding(0, 2, 8, 2) };
        btnCheck.Click += (_, _) => RunPortCheck();
        var btnOpenData = new Button { Text = "打开数据目录", Width = 110, Height = 28, Margin = new Padding(0, 2, 0, 2) };
        btnOpenData.Click += (_, _) => OpenFolder(AppPaths.Root);
        fwBar.Controls.AddRange(new Control[] { btnFw, btnCheck, btnAdmin, btnOpenData });
        net.Controls.Add(fwBar, 0, 2);
        net.SetColumnSpan(fwBar, 4);

        var hint = new Label
        {
            Text = "提示：“ID 服务器”和“中继服务器”都填上面这个公网地址即可，端口保持 21116 / 21117 时客户端无需写端口。",
            ForeColor = Color.FromArgb(110, 118, 130),
            AutoSize = false,
            Dock = DockStyle.Fill,
            Height = 24
        };
        net.Controls.Add(hint, 0, 3);
        net.SetColumnSpan(hint, 4);

        gbNet.Controls.Add(net);

        // 密钥
        var gbKey = new GroupBox { Text = " 连接密钥（Key） ", Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 8) };
        var keyLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3 };
        keyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        keyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        keyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));

        _txtKey.Dock = DockStyle.Fill; _txtKey.ReadOnly = true; _txtKey.Margin = new Padding(0, 4, 8, 4);
        _txtKey.Font = new Font("Consolas", 9.5F);
        var btnCopyKey = new Button { Text = "复制", Dock = DockStyle.Fill, Margin = new Padding(0, 4, 8, 4) };
        btnCopyKey.Click += (_, _) => CopyText(_txtKey.Text, "密钥已复制");
        var btnRegen = new Button { Text = "重新生成", Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
        btnRegen.Click += (_, _) => RegenerateKey();

        keyLayout.Controls.Add(_txtKey, 0, 0);
        keyLayout.Controls.Add(btnCopyKey, 1, 0);
        keyLayout.Controls.Add(btnRegen, 2, 0);
        gbKey.Controls.Add(keyLayout);

        // 运行控制
        var gbRun = new GroupBox { Text = " 运行控制 ", Dock = DockStyle.Fill, Padding = new Padding(12, 10, 12, 8) };
        var run = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6 };
        run.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        run.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        run.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));
        run.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 16));
        run.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        run.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        _btnStart.Text = "▶  启动服务";
        _btnStart.Dock = DockStyle.Fill; _btnStart.Height = 38;
        _btnStart.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        _btnStart.BackColor = Color.FromArgb(30, 144, 255);
        _btnStart.ForeColor = Color.White;
        _btnStart.FlatStyle = FlatStyle.Flat;
        _btnStart.Click += (_, _) => StartServer();

        _btnStop.Text = "■  停止服务";
        _btnStop.Dock = DockStyle.Fill; _btnStop.Height = 38;
        _btnStop.Enabled = false;
        _btnStop.Click += (_, _) => { _server.Stop(); RefreshState(); };

        _lblHbbs.Text = "hbbs：未运行";
        _lblHbbs.AutoSize = true;
        _lblHbbs.Margin = new Padding(16, 10, 0, 0);
        _lblHbbr.Text = "hbbr：未运行";
        _lblHbbr.AutoSize = true;
        _lblHbbr.Margin = new Padding(16, 10, 0, 0);

        _btnClean.Text = "清理残留";
        _btnClean.Dock = DockStyle.Fill;
        _btnClean.Height = 38;
        _btnClean.Click += (_, _) => CleanupOccupancy();

        run.Controls.Add(_btnStart, 0, 0);
        run.Controls.Add(_btnStop, 1, 0);
        run.Controls.Add(_btnClean, 2, 0);
        run.Controls.Add(_lblHbbs, 4, 0);
        run.Controls.Add(_lblHbbr, 5, 0);
        gbRun.Controls.Add(run);

        // 驻留
        var gbHost = new GroupBox { Text = " 开机自启与 Windows 服务 ", Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 8) };
        var hostLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 2 };
        hostLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        hostLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        hostLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        hostLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));

        _chkAutoStart.Text = "打开程序时自动启动服务";
        _chkAutoStart.AutoSize = true;
        _chkTray.Text = "关闭窗口时最小化到托盘";
        _chkTray.AutoSize = true;

        var btnInstall = new Button { Text = "安装为系统服务", Dock = DockStyle.Fill, Margin = new Padding(0, 2, 8, 6) };
        btnInstall.Click += (_, _) => RunServiceAction(install: true);
        var btnUninstall = new Button { Text = "卸载服务", Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 6) };
        btnUninstall.Click += (_, _) => RunServiceAction(install: false);

        _lblService.Text = "服务状态：检测中…";
        _lblService.AutoSize = false;
        _lblService.Dock = DockStyle.Fill;
        _lblService.ForeColor = Color.FromArgb(110, 118, 130);

        hostLayout.Controls.Add(_chkAutoStart, 0, 0);
        hostLayout.Controls.Add(_chkTray, 1, 0);
        hostLayout.Controls.Add(btnInstall, 2, 0);
        hostLayout.Controls.Add(btnUninstall, 3, 0);
        hostLayout.Controls.Add(_lblService, 0, 1);
        hostLayout.SetColumnSpan(_lblService, 4);
        gbHost.Controls.Add(hostLayout);

        root.Controls.Add(gbNet, 0, 0);
        root.Controls.Add(gbKey, 0, 1);
        root.Controls.Add(gbHost, 0, 2);
        scroll.Controls.Add(root);

        // 启停这一排在底栏固定住：窗口再小也不需要滚动就能点到启动/停止
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 92, Padding = new Padding(4, 2, 4, 4) };
        gbRun.Dock = DockStyle.Fill;
        bottom.Controls.Add(gbRun);

        // Dock 的布局顺序与 z-order 相反：先加 Fill，再加 Bottom
        page.Controls.Add(scroll);
        page.Controls.Add(bottom);
        return page;
    }

    private TabPage BuildClientPage()
    {
        var page = NewPage("② 客户端连接");
        _txtClient.Dock = DockStyle.Fill;
        _txtClient.ReadOnly = true;
        _txtClient.BackColor = Color.White;
        _txtClient.Font = new Font("Consolas", 10F);
        _txtClient.BorderStyle = BorderStyle.None;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(0, 8, 0, 0) };
        var btnCopy = new Button { Text = "复制全部配置", Width = 150, Height = 34 };
        btnCopy.Click += (_, _) => CopyText(_txtClient.Text, "客户端配置已复制");
        var btnDl = new Button { Text = "打开客户端下载页", Width = 160, Height = 34 };
        btnDl.Click += (_, _) => OpenUrl("https://github.com/rustdesk/rustdesk/releases/latest");
        var lbl = new Label
        {
            Text = "把下面两行填进客户端即可：服务器地址 + Key。",
            AutoSize = true,
            Margin = new Padding(12, 10, 0, 0),
            ForeColor = Color.FromArgb(110, 118, 130)
        };
        bar.Controls.AddRange(new Control[] { btnCopy, btnDl, lbl });

        page.Controls.Add(_txtClient);
        page.Controls.Add(bar);
        return page;
    }

    private TabPage BuildDevicePage()
    {
        var page = NewPage("③ 设备列表");
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(0, 4, 0, 4) };
        var btnRefresh = new Button { Text = "刷新", Width = 100, Height = 30 };
        btnRefresh.Click += (_, _) => ReloadDevices();
        _lblDevices.Text = "共 0 台设备";
        _lblDevices.AutoSize = true;
        _lblDevices.Margin = new Padding(12, 8, 0, 0);
        _lblDevices.ForeColor = Color.FromArgb(110, 118, 130);
        bar.Controls.Add(btnRefresh);
        bar.Controls.Add(_lblDevices);

        _grid.Dock = DockStyle.Fill;
        _grid.ReadOnly = true;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.BackgroundColor = Color.White;
        _grid.BorderStyle = BorderStyle.None;
        _grid.RowHeadersVisible = false;
        _grid.Columns.Add("id", "设备 ID");
        _grid.Columns.Add("host", "主机名");
        _grid.Columns.Add("platform", "系统");
        _grid.Columns.Add("version", "客户端版本");
        _grid.Columns.Add("user", "用户名");
        _grid.Columns.Add("state", "状态");
        if (_grid.Columns["id"] is { } idCol) idCol.FillWeight = 130;

        page.Controls.Add(_grid);
        page.Controls.Add(bar);
        return page;
    }

    private TabPage BuildLogPage()
    {
        var page = NewPage("④ 运行日志");
        _txtLog.Dock = DockStyle.Fill;
        _txtLog.Multiline = true;
        _txtLog.ReadOnly = true;
        _txtLog.ScrollBars = ScrollBars.Both;
        _txtLog.WordWrap = false;
        _txtLog.BackColor = Color.FromArgb(20, 24, 30);
        _txtLog.ForeColor = Color.FromArgb(200, 220, 235);
        _txtLog.Font = new Font("Consolas", 9F);
        _txtLog.BorderStyle = BorderStyle.None;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(0, 6, 0, 0) };
        _chkAutoScroll.Text = "自动滚动";
        _chkAutoScroll.Checked = true;
        _chkAutoScroll.AutoSize = true;
        _chkAutoScroll.Margin = new Padding(0, 8, 16, 0);
        var btnClear = new Button { Text = "清空", Width = 90, Height = 30 };
        btnClear.Click += (_, _) => _txtLog.Clear();
        var btnOpenLog = new Button { Text = "打开日志目录", Width = 130, Height = 30 };
        btnOpenLog.Click += (_, _) => OpenFolder(AppPaths.LogDir);
        bar.Controls.AddRange(new Control[] { _chkAutoScroll, btnClear, btnOpenLog });

        page.Controls.Add(_txtLog);
        page.Controls.Add(bar);
        return page;
    }

    private TabPage BuildHelpPage()
    {
        var page = NewPage("⑤ 说明与排障");
        var box = new RichTextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.White,
            Font = new Font("Microsoft YaHei UI", 9.5F),
            Text = HelpText()
        };
        page.Controls.Add(box);
        return page;
    }

    private Control BuildStatusBar()
    {
        var strip = new StatusStrip { BackColor = Color.FromArgb(235, 238, 243), SizingGrip = false };
        var dir = new ToolStripStatusLabel($"数据目录：{AppPaths.Root}")
        {
            IsLink = true,
            ForeColor = Color.FromArgb(70, 90, 120)
        };
        dir.Click += (_, _) => OpenFolder(AppPaths.Root);
        var admin = new ToolStripStatusLabel(AppPaths.IsAdministrator() ? "管理员模式" : "普通用户")
        {
            ForeColor = AppPaths.IsAdministrator() ? Color.SeaGreen : Color.DarkOrange
        };
        strip.Items.Add(dir);
        strip.Items.Add(new ToolStripStatusLabel { Spring = true });
        strip.Items.Add(admin);
        return strip;
    }

    // ---------------- 生命周期 ----------------

    private void OnFirstLoad(object? sender, EventArgs e)
    {
        try
        {
            _txtHost.Text = _cfg.PublicHost;
            _numIdPort.Value = _cfg.IdPort;
            _numRelayPort.Value = _cfg.RelayPort;
            _chkAutoStart.Checked = _cfg.StartOnLaunch;
            _chkTray.Checked = _cfg.MinimizeToTray;

            BinExtractor.Ensure();

            var key = KeyManager.ReadPublicKey();
            if (key.Length == 0) key = KeyManager.Generate();
            _txtKey.Text = key;

            AppendLog("系统", $"数据目录：{AppPaths.Root}");
            AppendLog("系统", $"已解压服务端组件：{AppPaths.BinDir}");
            if (string.IsNullOrWhiteSpace(_cfg.PublicHost))
            {
                AppendLog("系统", "尚未设置公网地址，正在自动检测…");
                _ = DetectIpAsync();
            }

            _loaded = true;
            RefreshState();
            ReloadDevices();

            if (_chkAutoStart.Checked && !ServiceManager.IsRunning())
            {
                AppendLog("系统", "按设置自动启动服务…");
                StartServer();
            }
            else if (ServiceManager.IsRunning())
            {
                AppendLog("系统", "检测到系统服务已在运行（由服务托管），本界面不重复启动。");
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "初始化失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// 按当前屏幕工作区收敛窗口：能放下就用设计尺寸并居中，放不下直接最大化。
    /// 缩放比例用 DeviceDpi 计算，避免在 125%/150% 的 1366×768 笔记本上把窗口撑出屏幕。
    /// </summary>
    private void FitToScreen()
    {
        var wa = Screen.FromControl(this).WorkingArea;
        var s = DeviceDpi / 96f;
        var wantW = (int)(1010 * s);
        var wantH = (int)(740 * s);

        // 最小可用尺寸也要按 DPI 缩放，否则在 150% 下根本无法缩到工作区以内
        MinimumSize = new Size((int)(640 * s), (int)(460 * s));

        if (wa.Width < wantW || wa.Height < wantH)
        {
            WindowState = FormWindowState.Maximized;
            return;
        }

        Size = new Size(Math.Min(wantW, wa.Width - 24), Math.Min(wantH, wa.Height - 48));
        Location = new Point(wa.Left + (wa.Width - Width) / 2, wa.Top + (wa.Height - Height) / 2);
    }

    private void OnClosing(object? sender, FormClosingEventArgs e)
    {
        SaveInputs();
        if (!_reallyExit && _chkTray.Checked && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            _tray.ShowBalloonTip(2500, "仍在后台运行", "程序已最小化到托盘，服务继续运行。右键托盘图标可退出。", ToolTipIcon.Info);
            return;
        }
        _timer.Stop();
        _server.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        try { _activate?.Dispose(); } catch { }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void SaveInputs()
    {
        _cfg.PublicHost = _txtHost.Text.Trim();
        _cfg.IdPort = (int)_numIdPort.Value;
        _cfg.RelayPort = (int)_numRelayPort.Value;
        _cfg.StartOnLaunch = _chkAutoStart.Checked;
        _cfg.MinimizeToTray = _chkTray.Checked;
        _cfg.Save();
    }

    // ---------------- 操作 ----------------

    private async Task DetectIpAsync()
    {
        AppendLog("系统", "正在检测公网 IP…");
        var ip = await NetUtil.DetectPublicIpAsync();
        if (ip.Length > 0)
        {
            _txtHost.Text = ip;
            SaveInputs();
            AppendLog("系统", "公网 IP：" + ip);
            RefreshClientText();
        }
        else
        {
            AppendLog("系统", "自动检测失败，请手动填写公网地址。");
            MessageBox.Show(this, "没能自动获取公网 IP，请手动填写你的服务器公网地址或域名。", "提示",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void StartServer()
    {
        SaveInputs();
        if (string.IsNullOrWhiteSpace(_cfg.PublicHost))
        {
            MessageBox.Show(this, "请先填写公网地址（或点“自动检测公网 IP”）。", "缺少公网地址",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (_cfg.IdPort == _cfg.RelayPort)
        {
            MessageBox.Show(this, "ID 服务器端口和中继端口不能相同。", "端口冲突", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (ServiceManager.IsInstalled() && ServiceManager.IsRunning())
        {
            AppendLog("系统", "系统服务已在运行，界面不再重复启动。要改由界面托管，请先“卸载服务”。");
            MessageBox.Show(this,
                "RustDesk 已经由 Windows 服务在运行。再启动一份会抢同一个端口（报 10013/10048），两边都起不来。\n\n" +
                "· 想继续用服务托管：关掉本窗口即可；\n" +
                "· 想改由界面托管：先点“卸载服务”，再点“启动服务”。",
                "服务已在运行", MessageBoxButtons.OK, MessageBoxIcon.Information);
            RefreshState();
            return;
        }

        var stats = PortDiagnostics.Check(_cfg);
        var mine = stats.Where(s => s.Mine).ToList();
        if (mine.Count > 0 && !_server.IsRunning)
        {
            // 端口被本程序的 hbbs/hbbr 占着，但我们手上没有它的句柄 —— 典型是上次异常退出留下的残留
            AppendLog("系统", "检测到残留的 hbbs/hbbr 仍占着端口：" +
                string.Join(" | ", mine.Select(s => $"{s.Proto}{s.Port}")));
            if (MessageBox.Show(this,
                    "端口已被本程序的 hbbs/hbbr 占着，多半是上次没退干净留下的残留进程。\n\n" +
                    "点“是”结束它们再启动，点“否”取消。",
                    "已有 hbbs/hbbr 在运行", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;
            CleanupOccupancy(askFirst: false);
            stats = PortDiagnostics.Check(_cfg);
        }

        var bad = stats.Where(s => !s.Free && !s.Mine).ToList();
        if (bad.Count > 0)
        {
            var detail = string.Join("\n", bad.Select(s => $"  {s.Proto} {s.Port}：{s.Reason}"));
            AppendLog("系统", "端口自检未通过：" + detail.Replace(Environment.NewLine, " | "));
            if (MessageBox.Show(this,
                    "以下端口当前不可用：\n\n" + detail + "\n\n点“是”查看体检报告与解决办法，点“否”仍然尝试启动。",
                    "端口自检未通过", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                RunPortCheck();
                return;
            }
        }

        try
        {
            _startedAt = DateTime.Now;
            _pendingPortAlert = false;
            _portHintShown = false;
            _server.Start(_cfg);
            AppendLog("系统", $"服务已启动：ID {_cfg.PublicHost}:{_cfg.IdPort}，中继 {_cfg.PublicHost}:{_cfg.RelayPort}");
            RefreshClientText();
            RefreshState();
        }
        catch (Exception ex)
        {
            AppendLog("系统", "启动失败：" + ex.Message);
            MessageBox.Show(this, "启动失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyFirewall()
    {
        if (!AppPaths.IsAdministrator())
        {
            if (MessageBox.Show(this, "放行防火墙端口需要管理员权限，是否以管理员身份重新启动？", "需要提权",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                RelaunchAsAdmin();
            return;
        }
        try
        {
            SaveInputs();
            var output = FirewallManager.Apply(_cfg);
            AppendLog("系统", "防火墙规则已更新：" + output.Replace(Environment.NewLine, " | "));
            MessageBox.Show(this, "已放行以下端口：\n\nTCP " + FirewallManager.PortsOf(_cfg).tcp +
                                  "\nUDP " + FirewallManager.PortsOf(_cfg).udp +
                                  "\n\n请确认云服务器安全组也放行了这些端口。", "完成",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RegenerateKey()
    {
        if (MessageBox.Show(this,
                "重新生成密钥后，所有已配置的客户端都必须重新填写新 Key，否则无法连接。\n确定继续吗？",
                "重新生成密钥", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        try
        {
            var wasRunning = _server.IsRunning;
            _server.Stop();
            var key = KeyManager.Generate();
            _txtKey.Text = key;
            AppendLog("系统", "已生成新密钥，请把新 Key 填到所有客户端。");
            RefreshClientText();
            if (wasRunning) StartServer();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "生成失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RunServiceAction(bool install)
    {
        if (!AppPaths.IsAdministrator())
        {
            if (MessageBox.Show(this, "该操作需要管理员权限，是否以管理员身份重新启动本程序？", "需要提权",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                RelaunchAsAdmin();
            return;
        }
        try
        {
            if (install && _server.IsRunning)
            {
                AppendLog("系统", "安装服务前先停止界面托管的 hbbs/hbbr，避免两边抢端口。");
                _server.Stop();
            }
            var res = install ? ServiceManager.Install() : ServiceManager.Uninstall();
            AppendLog("系统", (install ? "安装服务：" : "卸载服务：") + res.Message.Replace(Environment.NewLine, " "));
            if (res.Raw.Length > 0)
                AppendLog("系统", "sc 原始返回：" + res.Raw.Replace(Environment.NewLine, " | "));
            MessageBox.Show(this, res.Message,
                install ? (res.Ok ? "服务已安装" : "服务安装未完成") : (res.Ok ? "服务已卸载" : "服务卸载未完成"),
                MessageBoxButtons.OK, res.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            RefreshState();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void RelaunchAsAdmin()
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath ?? Application.ExecutablePath)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            Close();
        }
        catch { }
    }

    private void ReloadDevices()
    {
        var rows = DeviceStore.Load(out var err);
        _grid.Rows.Clear();
        foreach (var r in rows)
            _grid.Rows.Add(r.Id, r.Hostname, r.Platform, r.Version, r.User, r.LastSeen);
        _lblDevices.Text = rows.Count == 0
            ? ("共 0 台设备" + (err.Length > 0 ? "（" + err + "）" : ""))
            : $"共 {rows.Count} 台设备";
    }

    // ---------------- 状态刷新 ----------------

    private void RefreshState()
    {
        var hbbs = _server.HbbsRunning;
        var hbbr = _server.HbbrRunning;
        var running = hbbs || hbbr;

        var installed = ServiceManager.IsInstalled();
        var svcRunning = installed && ServiceManager.IsRunning();

        _btnStart.Enabled = !running && !svcRunning;
        _btnStart.BackColor = running || svcRunning ? Color.FromArgb(150, 165, 182) : Color.FromArgb(30, 144, 255);
        _btnStop.Enabled = running;
        // 服务托管时本界面拿不到子进程句柄，但服务确实在跑，别显示成"未运行"误导人
        if (!running && svcRunning)
        {
            _lblHbbs.Text = "hbbs：由 Windows 服务托管";
            _lblHbbr.Text = "hbbr：由 Windows 服务托管";
            _lblHbbs.ForeColor = Color.SeaGreen;
            _lblHbbr.ForeColor = Color.SeaGreen;
        }
        else
        {
            _lblHbbs.Text = hbbs ? $"hbbs：运行中 (PID {_server.HbbsPid})" : "hbbs：未运行";
            _lblHbbr.Text = hbbr ? $"hbbr：运行中 (PID {_server.HbbrPid})" : "hbbr：未运行";
            _lblHbbs.ForeColor = hbbs ? Color.SeaGreen : Color.Gray;
            _lblHbbr.ForeColor = hbbr ? Color.SeaGreen : Color.Gray;
        }

        _lblHeaderState.Text = running || svcRunning ? "● 运行中" : "● 已停止";
        _lblHeaderState.ForeColor = running || svcRunning ? Color.FromArgb(80, 220, 140) : Color.FromArgb(255, 120, 110);

        _lblService.Text = installed
            ? $"Windows 服务：已安装{(svcRunning ? "，正在运行（登录前即可用）" : "，当前已停止")}"
            : "Windows 服务：未安装（仅本界面运行时有效）";
        _lblService.ForeColor = svcRunning ? Color.SeaGreen : installed ? Color.DarkOrange : Color.Gray;

        // 两个进程都退出且日志里出现过 10013/10048：被端口挡住了，给一次可操作提示
        if (_pendingPortAlert && !_portHintShown && !running && DateTime.Now - _startedAt < TimeSpan.FromSeconds(60))
        {
            _portHintShown = true;
            _pendingPortAlert = false;
            AppendLog("系统", "hbbs/hbbr 因端口问题退出（10013 端口被其他进程独占或落在 Windows 保留段 / 10048 端口被占用）。点“端口自检”，报告会写出占用进程名与 PID。");
            _tray.ShowBalloonTip(3000, "服务没能启动", "端口不可用：点“端口自检”查看解决办法。", ToolTipIcon.Warning);
        }

        if (_loaded) RefreshClientText();
    }

    private void RefreshClientText()
    {
        var host = _txtHost.Text.Trim();
        if (host.Length == 0) host = "<你的服务器公网IP>";
        var key = _txtKey.Text.Trim();
        if (key.Length == 0) key = "<点击重新生成获取 Key>";

        var idPort = (int)_numIdPort.Value;
        var relayPort = (int)_numRelayPort.Value;
        var idSuffix = idPort == 21116 ? host : $"{host}:{idPort}";
        var relaySuffix = relayPort == 21117 ? host : $"{host}:{relayPort}";

        var sb = new StringBuilder();
        sb.AppendLine("================  RustDesk 客户端连接参数  ================");
        sb.AppendLine();
        sb.AppendLine($"  服务器地址    {host}");
        sb.AppendLine($"  Key          {key}");
        sb.AppendLine();
        sb.AppendLine("--------------------------------------------------------");
        sb.AppendLine("【Windows】两种方式任选其一");
        sb.AppendLine("  方式 1（最省事）：把 rustdesk.exe 重命名为下面这个名字，双击运行即自动配置：");
        sb.AppendLine($"      rustdesk-host={idSuffix},key={key}.exe");
        sb.AppendLine("  方式 2（图形界面）：设置 → 网络 → 解锁网络设置");
        sb.AppendLine($"      ID 服务器：{idSuffix}");
        sb.AppendLine($"      中继服务器：{relaySuffix}");
        sb.AppendLine($"      API 服务器：（留空）");
        sb.AppendLine($"      Key：{key}");
        sb.AppendLine();
        sb.AppendLine("【Linux】");
        sb.AppendLine("  方式 1：客户端 设置 → 网络，同上填写；");
        sb.AppendLine("  方式 2：编辑 ~/.config/rustdesk/RustDesk2.toml，在 [options] 中加入：");
        sb.AppendLine($"      custom-rendezvous-server = '{idSuffix}'");
        sb.AppendLine($"      relay-server = '{relaySuffix}'");
        sb.AppendLine($"      key = '{key}'");
        sb.AppendLine("  方式 3：用重命名参数启动：");
        sb.AppendLine($"      ./rustdesk --config \"host={idSuffix},key={key}\"");
        sb.AppendLine();
        sb.AppendLine("【Android / iOS】");
        sb.AppendLine("  设置 → ID/中继服务器：");
        sb.AppendLine($"      ID 服务器：{idSuffix}");
        sb.AppendLine($"      中继服务器：{relaySuffix}");
        sb.AppendLine($"      Key：{key}");
        sb.AppendLine();
        sb.AppendLine("--------------------------------------------------------");
        sb.AppendLine("【连接关系】");
        sb.AppendLine("  被控端与控制端都要填上面的服务器 + Key；");
        sb.AppendLine("  ⚠ ID/中继服务器只填 IP 或 IP:端口，不要加 http:// —— 加了会被当成主机名，报 11001“不知道这样的主机”；");
        sb.AppendLine("    http:// 只有“API 服务器”那一栏才用（走 rustdesk-api 时才是 21114），没部署 API 就留空。");
        sb.AppendLine($"  ID 服务器 TCP/UDP {_numIdPort.Value}，NAT 测试 TCP {_numIdPort.Value - 1}；");
        sb.AppendLine($"  中继 TCP {_numRelayPort.Value}；WebSocket TCP {_numIdPort.Value + 2} / {_numRelayPort.Value + 2}。");
        sb.AppendLine();
        sb.AppendLine("【3Mbps 带宽提示】");
        sb.AppendLine("  能 P2P 打洞成功时不消耗服务器带宽；打洞失败才会走中继，");
        sb.AppendLine("  3Mbps 建议客户端画质选“流畅/自适应”，关闭“高质量(硬件编码)”中的 4K。");

        var text = sb.ToString();
        if (_txtClient.Text != text) _txtClient.Text = text;
    }

    private void AppendLog(string source, string line)
    {
        SafeUi(() =>
        {
            _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {source,-2} {line}{Environment.NewLine}");
            if (_chkAutoScroll.Checked)
            {
                _txtLog.SelectionStart = _txtLog.TextLength;
                _txtLog.ScrollToCaret();
            }
        });
    }

    private void OnLog(string source, string line)
    {
        if (line.Contains("os error 10013") || line.Contains("10048") || line.Contains("10013"))
            _pendingPortAlert = true;
        AppendLog(source, line);
    }

    /// <summary>端口自检：把结果写进日志并弹窗。</summary>
    private void RunPortCheck()
    {
        SaveInputs();
        var stats = PortDiagnostics.Check(_cfg);
        var report = PortDiagnostics.Report(_cfg, stats,
            PortDiagnostics.ExcludedRanges("tcp"), PortDiagnostics.ExcludedRanges("udp"));
        AppendLog("系统", "端口体检：" + string.Join(" | ",
            stats.Select(s => $"{(s.Free ? "OK" : "BAD")} {s.Proto}{s.Port}")));

        var bad = stats.Where(s => !s.Free && !s.Mine).ToList();
        MessageBox.Show(this, report, "端口体检", MessageBoxButtons.OK,
            bad.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);

        if (bad.Count > 0 && MessageBox.Show(this,
                "要不要直接清理？\n\n会结束所有 hbbs/hbbr 进程；若安装过 Windows 服务，也会停止并删除它。\n" +
                "只动本程序自己的东西，不影响其他软件。",
                "清理残留", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            CleanupOccupancy(askFirst: false);
    }

    private void SafeUi(Action action)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch { }
    }

    /// <summary>托盘右键菜单：最小化后也能启动/停止/清理/退出，不然摸不着人。</summary>
    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        var miShow = new ToolStripMenuItem("显示主界面") { Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold) };
        miShow.Click += (_, _) => RestoreFromTray();

        var miStart = new ToolStripMenuItem("启动服务");
        miStart.Click += (_, _) => StartServer();
        var miStop = new ToolStripMenuItem("停止服务");
        miStop.Click += (_, _) => { _server.Stop(); RefreshState(); };
        var miClean = new ToolStripMenuItem("清理残留 hbbs/hbbr");
        miClean.Click += (_, _) => CleanupOccupancy();
        var miDir = new ToolStripMenuItem("打开数据目录");
        miDir.Click += (_, _) => OpenFolder(AppPaths.Root);
        var miExit = new ToolStripMenuItem("退出");
        miExit.Click += (_, _) => ExitApp();

        menu.Items.Add(miShow);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(miStart);
        menu.Items.Add(miStop);
        menu.Items.Add(miClean);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(miDir);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(miExit);

        menu.Opening += (_, _) =>
        {
            var running = _server.IsRunning;
            miStart.Enabled = !running && !ServiceManager.IsRunning();
            miStop.Enabled = running;
        };
        return menu;
    }

    /// <summary>真正退出：先把 hbbs/hbbr 收干净，别留它们在后台占端口。</summary>
    private void ExitApp()
    {
        if (_server.IsRunning)
        {
            if (MessageBox.Show(this,
                    "服务正在运行，退出会同时停止 hbbs/hbbr。\n\n" +
                    "（不停掉的话它们会留在后台继续占着端口，下次启动就会报 10013。）\n\n确定退出？",
                    "退出", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            _server.Stop();
        }
        _reallyExit = true;
        Close();
    }

    /// <summary>兜底清场：停界面进程、停并删服务、杀掉所有 hbbs/hbbr，然后重新体检。</summary>
    private void CleanupOccupancy(bool askFirst = true)
    {
        if (askFirst && MessageBox.Show(this,
                "将做三件事：\n" +
                "  1. 停止界面托管的 hbbs/hbbr；\n" +
                "  2. 若安装过 Windows 服务，停止并删除它；\n" +
                "  3. 结束所有残留的 hbbs.exe / hbbr.exe 进程。\n\n" +
                "只动本程序自己的东西，不影响其他软件。确定继续？",
                "清理残留", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        _server.Stop();
        var sb = new StringBuilder();
        sb.AppendLine("· 已停止界面托管的 hbbs/hbbr。");

        if (ServiceManager.IsInstalled())
        {
            try
            {
                var r = ServiceManager.Uninstall();
                sb.AppendLine("· 系统服务：" + r.Message.Replace(Environment.NewLine, " "));
            }
            catch (Exception ex)
            {
                sb.AppendLine("· 卸载系统服务失败：" + ex.Message + "（请以管理员身份运行本程序）");
            }
        }
        else
        {
            sb.AppendLine("· 没有安装系统服务。");
        }

        var killed = PortDiagnostics.KillStrays();
        sb.AppendLine(killed.Count > 0
            ? $"· 已结束残留进程 PID：{string.Join(", ", killed)}"
            : "· 没有发现残留的 hbbs/hbbr 进程。");

        RefreshState();
        var stats = PortDiagnostics.Check(_cfg);
        var bad = stats.Where(s => !s.Free && !s.Mine).ToList();
        sb.AppendLine();
        if (bad.Count == 0)
        {
            sb.AppendLine("端口现在全部可用，可以点“启动服务”。");
        }
        else
        {
            sb.AppendLine("清理后仍有端口不可用：");
            foreach (var s in bad) sb.AppendLine($"  × {s.Proto} {s.Port}：{s.Reason}");
            sb.AppendLine();
            sb.AppendLine("这些是别的程序占着的，点“端口自检”看报告里的处理办法。");
        }

        AppendLog("系统", "清理残留：" + sb.ToString().Replace(Environment.NewLine, " | "));
        MessageBox.Show(this, sb.ToString(), bad.Count == 0 ? "清理完成" : "仍有端口不可用",
            MessageBoxButtons.OK, bad.Count == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    // ---------------- 小工具 ----------------

    private void CopyText(string text, string tip)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            _tray.ShowBalloonTip(1500, "已复制", tip, ToolTipIcon.Info);
        }
        catch { }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private static string HelpText() => string.Join(Environment.NewLine, new[]
    {
        "一、这是什么？",
        "    把 RustDesk 官方开源服务端（hbbs 信令/ID 服务器 + hbbr 中继服务器）打包成一个图形化 EXE，",
        "    双击即可在你的 Windows Server 上一键部署，避免命令行、Docker 和 NSSM 的折腾。",
        "",
        "二、三步上线",
        "    1) 点“自动检测公网 IP”（或手动填域名），确认端口 21116/21117 未被占用；",
        "    2) 点“一键放行防火墙端口”（需要管理员权限）；",
        "    3) 点“启动服务”。把 ② 页面里的服务器地址和 Key 填到所有客户端即可。",
        "",
        "三、开机自启",
        "    点“安装为系统服务”：会以 Windows 服务方式注册，服务器重启、无人登录也能自启。",
        "    注意：服务运行时“启动服务”按钮会变灰，避免两边抢端口；要改回界面托管，先点“卸载服务”。",
        "    托盘图标右键有菜单：显示主界面 / 启动服务 / 停止服务 / 清理残留 / 打开数据目录 / 退出。",
        "    窗口关掉后服务还在跑，要真的退出请用托盘菜单里的“退出”（会先停掉 hbbs/hbbr）。",
        "    忘了程序在哪：再双击一次 exe，会把已经在跑的那个窗口叫出来，不会开第二份。",
        "",
        "四、3Mbps 小带宽怎么用",
        "    · RustDesk 优先 P2P 直连，打洞成功时服务器只走信令，几乎不占带宽；",
        "    · 打洞失败才走 hbbr 中继，此时 3Mbps ≈ 1080p 30fps 流畅档；",
        "    · 建议客户端：画质“自适应/流畅”，关闭 4K，关闭“高质量硬件编码”里的高码率选项；",
        "    · 云主机安全组/防火墙务必放行 TCP 21115-21119、UDP 21116。",
        "",
        "五、让 AI 操作远程电脑",
        "    本程序只负责“连接通道”。要让 AI 直接操控被控机，有两条现成路线：",
        "    · 路线 A（推荐，官方生态）：部署 rustdesk-api（Go 单文件，自带 Web 管理台 + REST API），",
        "      再接 rustdesk-mcp，AI 即可通过 MCP 调用设备列表、截图、键鼠、命令；",
        "    · 路线 B（通用）：在被控机装一个 MCP/Agent（如 computer-use 类），把“操作”留在本机执行，",
        "      RustDesk 只负责人工接管和画面核对。",
        "    详细步骤见随包 docs/AI操作远程电脑.md。",
        "",
        "六、常见问题",
        "    · 客户端连不上：检查公网 IP 是否填错、安全组是否放行、Key 是否一致；",
        "    · 能连但很卡：大概率走了中继，检查 UDP 21116 是否被运营商或安全组阻断（UDP 不通就只能中继）；",
        "    · 客户端报 11001「不知道这样的主机」：ID/中继服务器填成了 http://IP:端口，去掉 http:// 只留 IP 或 IP:端口；",
        "    · 端口自检：会逐个试绑 5 个 TCP + 1 个 UDP，失败的端口直接写出占用进程名与 PID；",
        "    · 报 os error 10013 且报告写了 hbbs/hbbr/RustDeskServerManager：就是自己上一份没退干净，",
        "      先 sc stop/delete 服务，再 taskkill hbbs.exe、hbbr.exe，然后重新启动（界面与服务只能开一个）；",
        "    · 报 os error 10013 且报告没写进程名：端口落在 Windows 保留段（Hyper-V/WSL2/Docker 开机占一段），",
        "      解法：换个端口 / net stop winnat 再 net start winnat 后立刻启动 / 用 netsh 永久排除该段；",
        "    · 报 os error 10048：多半是界面和系统服务各起了一份，查 sc query 与 tasklist，只留一个；",
        "    · 数据在哪：默认 C:\\ProgramData\\RustDeskServerManager（设备库 data\\db_v2.sqlite3，密钥同目录）。",
        "",
        "七、许可",
        "    hbbs/hbbr 来自 rustdesk-server（AGPL-3.0），本封装程序仅做进程托管与配置，不修改其二进制。",
        "    商用请自行评估 AGPL 义务；RustDesk 商标归其所有者。"
    });
}
