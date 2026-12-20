Option Strict Off

Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace DiskSentry

    Public Class MainForm
        Inherits Form

        Private ReadOnly _state As New AppState()
        Private ReadOnly _nav As New NavBar()
        Private ReadOnly _content As New Panel With {.Dock = DockStyle.Fill}
        Private ReadOnly _pages As New List(Of Control)
        Private ReadOnly _disks As DisksPage
        Private ReadOnly _writers As WritersPage
        Private ReadOnly _wear As WearPage
        Private ReadOnly _fix As FixPage
        Private ReadOnly _repair As RepairPage
        Private ReadOnly _settings As SettingsPage
        Private ReadOnly _statusLabel As New ToolStripStatusLabel With {.Spring = True, .TextAlign = ContentAlignment.MiddleLeft}
        Private ReadOnly _monLabel As New ToolStripStatusLabel With {.TextAlign = ContentAlignment.MiddleRight}
        Private ReadOnly _banner As FlowLayoutPanel
        Private ReadOnly _bannerText As Label
        Private ReadOnly _tray As New NotifyIcon()
        Private ReadOnly _trayMenu As New ContextMenuStrip()
        Private ReadOnly _pauseItem As ToolStripMenuItem
        Private ReadOnly _flushTimer As New System.Windows.Forms.Timer With {.Interval = 5 * 60000}   ' history saved every 5 minutes (and on exit): keeps DiskSentry's own writes tiny
        Private ReadOnly _alertTimer As New System.Windows.Forms.Timer With {.Interval = 30000}
        Private ReadOnly _diskTimer As New System.Windows.Forms.Timer With {.Interval = 10 * 60000}
        Private _update As UpdateInfo
        Private _exiting As Boolean
        Private _trayHintShown As Boolean
        Private _lastDiskRead As DateTime = DateTime.MinValue
        Private ReadOnly _diskDayAlerted As New HashSet(Of String)
        Private ReadOnly _tempAlerted As New Dictionary(Of Integer, DateTime)
        Private _showEvent As EventWaitHandle

        Public Property SelfTestDir As String = ""
        Public Property StartInTray As Boolean

        Public Sub New()
            Text = "DiskSentry"
            Icon = UiTheme.AppIcon()
            Size = Ui.DpxSize(1280, 820)
            MinimumSize = Ui.DpxSize(980, 640)
            StartPosition = FormStartPosition.CenterScreen
            Font = Ui.FontBody

            ' ---- header ----
            Dim header As New Panel With {.Dock = DockStyle.Top, .Height = Ui.Dpx(66), .Tag = "header"}
            Dim pic As New PictureBox With {.Size = Ui.DpxSize(44, 44), .Location = New Point(Ui.Dpx(16), Ui.Dpx(11)), .SizeMode = PictureBoxSizeMode.Zoom, .BackColor = Color.Transparent}
            Try
                Using s = GetType(MainForm).Assembly.GetManifestResourceStream("app.ico")
                    If s IsNot Nothing Then
                        Using ic As New Icon(s, New Size(48, 48))
                            pic.Image = ic.ToBitmap()
                        End Using
                    End If
                End Using
            Catch
            End Try
            Dim title As New Label With {.Text = "DiskSentry", .Font = New Font("Segoe UI Semibold", 15.0F), .AutoSize = True, .Location = New Point(Ui.Dpx(68), Ui.Dpx(8)),
                                         .ForeColor = Color.White, .BackColor = Color.Transparent, .Tag = "keep"}
            Dim subtitle As New Label With {.Text = "What wears out your disks, how healthy they are, and repairs  " & ChrW(&H2022) & "  version " & Updater.CurrentVersion().ToString(),
                                            .Font = Ui.FontSmall, .AutoSize = True, .Location = New Point(Ui.Dpx(70), Ui.Dpx(38)), .ForeColor = Color.FromArgb(156, 163, 175),
                                            .BackColor = Color.Transparent, .Tag = "keep"}
            Dim right As New FlowLayoutPanel With {.Dock = DockStyle.Right, .FlowDirection = FlowDirection.RightToLeft, .Width = Ui.Dpx(420), .Padding = Ui.DpxPad(0, 16, 14, 0),
                                                   .BackColor = Color.Transparent, .Tag = "keep", .WrapContents = False}
            Dim bUpdate = Ui.Btn("Check for updates", ButtonKind.Header)
            Dim bReport = Ui.Btn("Export report...", ButtonKind.Header)
            right.Controls.AddRange({bUpdate, bReport})
            header.Controls.AddRange({pic, title, subtitle, right})
            AddHandler bUpdate.Click, Async Sub() Await CheckUpdatesAsync(True)
            AddHandler bReport.Click, AddressOf ExportReport

            ' ---- update banner ----
            _banner = New FlowLayoutPanel With {.Dock = DockStyle.Top, .Height = Ui.Dpx(46), .Padding = Ui.DpxPad(14, 8, 14, 4), .Visible = False, .WrapContents = False, .Tag = "card"}
            _bannerText = Ui.Lbl("", Ui.FontBold)
            _bannerText.Margin = Ui.DpxPad(0, 7, 12, 0)
            Dim bNow = Ui.Btn("Update now", ButtonKind.Primary)
            Dim bNotes = Ui.Btn("What's new", ButtonKind.Neutral)
            Dim bLater = Ui.Btn("Later", ButtonKind.Neutral)
            _banner.Controls.AddRange({_bannerText, bNow, bNotes, bLater})
            AddHandler bNow.Click, Async Sub() Await InstallUpdateAsync()
            AddHandler bNotes.Click, Sub()
                                         If _update IsNot Nothing Then MessageBox.Show(Me, If(_update.Notes <> "", _update.Notes, "No notes for this version."),
                                                                                       "DiskSentry " & _update.Version.ToString(), MessageBoxButtons.OK, MessageBoxIcon.Information)
                                     End Sub
            AddHandler bLater.Click, Sub() _banner.Visible = False

            ' ---- pages ----
            _disks = New DisksPage(_state)
            _writers = New WritersPage(_state)
            _wear = New WearPage(_state)
            _fix = New FixPage(_state)
            _repair = New RepairPage(_state)
            _settings = New SettingsPage(_state)
            _pages.AddRange({_disks, _writers, _wear, _fix, _repair, _settings})
            For Each p In _pages
                p.Visible = False
                _content.Controls.Add(p)
            Next
            _disks.Visible = True
            _nav.SetItems("Disks", "What writes", "Wear", "Reduce writes", "Check && repair", "Settings")
            AddHandler _nav.SelectedChanged, Sub() ShowPage(_nav.SelectedIndex)
            AddHandler _settings.MonitorSettingChanged, Sub() ApplyMonitorSetting()

            Dim status As New StatusStrip With {.SizingGrip = True}
            status.Items.Add(_statusLabel)
            status.Items.Add(_monLabel)

            Controls.Add(_content)
            Controls.Add(_nav)
            Controls.Add(_banner)
            Controls.Add(header)
            Controls.Add(status)

            ' ---- tray ----
            _trayMenu.Items.Add("Open DiskSentry", Nothing, Sub() ShowFromTray())
            _pauseItem = New ToolStripMenuItem("Pause recording", Nothing, Sub() TogglePause())
            _trayMenu.Items.Add(_pauseItem)
            _trayMenu.Items.Add(New ToolStripSeparator())
            _trayMenu.Items.Add("Exit", Nothing, Sub() ExitApp())
            UiTheme.ApplyMenu(_trayMenu)
            _tray.Icon = UiTheme.TrayIcon()
            _tray.Text = "DiskSentry"
            _tray.ContextMenuStrip = _trayMenu
            _tray.Visible = True
            AddHandler _tray.DoubleClick, Sub() ShowFromTray()
            AddHandler _tray.BalloonTipClicked, Sub() ShowFromTray()

            AddHandler _flushTimer.Tick, Sub() OnFlushTick()
            AddHandler _alertTimer.Tick, Sub() OnAlertTick()
            AddHandler _diskTimer.Tick, Async Sub() Await OnDiskTickAsync()

            UiTheme.Apply(Me)
        End Sub

        Private Sub ShowPage(i As Integer)
            For k As Integer = 0 To _pages.Count - 1
                _pages(k).Visible = (k = i)
            Next
        End Sub

        Public Sub SetStatus(text As String)
            If InvokeRequired Then
                BeginInvoke(Sub() SetStatus(text))
                Return
            End If
            _statusLabel.Text = text
        End Sub

        Private Sub UpdateMonitorLabel()
            If _state.Monitor.IsRunning Then
                _monLabel.Text = "Recording writes" & If(_state.MonitorSince.HasValue, " since " & _state.MonitorSince.Value.ToString("HH:mm"), "")
                _monLabel.ForeColor = UiTheme.Green
                _pauseItem.Text = "Pause recording"
            Else
                _monLabel.Text = If(_state.Settings.MonitorWrites, "Not recording (" & _state.Monitor.LastError & ")", "Recording off")
                _monLabel.ForeColor = UiTheme.TextMuted
                _pauseItem.Text = "Resume recording"
            End If
        End Sub

        Protected Overrides Sub SetVisibleCore(value As Boolean)
            ' started with Windows: stay hidden in the tray until opened
            If StartInTray AndAlso Not IsHandleCreated AndAlso value Then
                CreateHandle()
                value = False
                BeginInvoke(Sub() OnStartedAsync())
            End If
            MyBase.SetVisibleCore(value)
        End Sub

        Protected Overrides Sub OnLoad(e As EventArgs)
            MyBase.OnLoad(e)
            UiTheme.FitToScreen(Me)
        End Sub

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            If Not StartInTray Then OnStartedAsync()
        End Sub

        Private _started As Boolean

        Private Async Sub OnStartedAsync()
            If _started Then Return
            _started = True
            ' a second copy asks this one to show itself
            Try
                _showEvent = New EventWaitHandle(False, EventResetMode.AutoReset, "Global\DiskSentry_Show")
                Dim ev = _showEvent
                Dim th As New Thread(Sub()
                                         While True
                                             Try
                                                 ev.WaitOne()
                                                 If _exiting Then Return
                                                 BeginInvoke(Sub() ShowFromTray())
                                             Catch
                                                 Return
                                             End Try
                                         End While
                                     End Sub) With {.IsBackground = True}
                th.Start()
            Catch ex As Exception
                Log.Write("Show event", ex)
            End Try

            ApplyMonitorSetting()
            _state.History.Prune(_state.Settings.KeepHistoryDays, DateTime.Today)
            _flushTimer.Start()
            _alertTimer.Start()
            _diskTimer.Start()
            SetStatus("Reading the disks...")
            Try
                Dim warnings = Await _state.LoadDisksAsync()
                _lastDiskRead = DateTime.Now
                SetStatus(_state.Disks.Count & " disk(s): " & String.Join(",  ", _state.Disks.Select(Function(d) "Disk " & d.Number & " " & Fmt.LevelText(d.Level))))
                ShowHealthWarnings(warnings)
                UpdateTrayIcon()
            Catch ex As Exception
                Log.Write("Start-up failed", ex)
                SetStatus("Reading the disks failed: " & ex.Message)
            End Try
            Try
                _settings.SyncAutostart()
            Catch
            End Try
            If SelfTestDir <> "" Then
                Await RunSelfTestAsync()
                ExitApp()
                Return
            End If
            If _state.Settings.CheckForUpdates Then Await CheckUpdatesAsync(False)
        End Sub

        Private Sub ApplyMonitorSetting()
            If _state.Settings.MonitorWrites Then
                If Not _state.StartMonitor() Then Log.Write("Monitor did not start: " & _state.Monitor.LastError)
            Else
                _state.StopMonitor()
            End If
            UpdateMonitorLabel()
        End Sub

        Private Sub TogglePause()
            If _state.Monitor.IsRunning Then
                _state.StopMonitor()
            Else
                _state.StartMonitor()
            End If
            UpdateMonitorLabel()
        End Sub

        ' ---------------- timers and alerts ----------------

        Private Sub OnFlushTick()
            _state.FlushHistory()
            UpdateMonitorLabel()
            If Not _state.Settings.AlertsEnabled Then Return
            ' a disk got more than the daily limit today
            Dim limit As Long = CLng(_state.Settings.AlertDiskGbPerDay * Advisor.GB)
            Dim today = _state.History.LoadDay(WriteHistoryStore.DayKey(DateTime.Now))
            For Each g In today.Entries.Where(Function(x) Not IsHiddenApp(x.App)).GroupBy(Function(x) x.Disk)
                Dim sum = g.Sum(Function(x) x.Written)
                Dim key = today.Day & "|" & g.Key
                If sum >= limit AndAlso _diskDayAlerted.Add(key) Then
                    Dim top = g.OrderByDescending(Function(x) x.Written).First()
                    Notify(_state.DiskName(g.Key) & " got " & Fmt.Bytes(sum) & " today", "Most of it from " & top.App & " (" & Fmt.Bytes(top.Written) & ").", ToolTipIcon.Warning)
                End If
            Next
        End Sub

        Private Sub OnAlertTick()
            If Not _state.Settings.AlertsEnabled Then Return
            Dim limit As Long = CLng(_state.Settings.AlertAppGbPerHour * Advisor.GB)
            Dim hits = _state.Alerts.TakeOverLimit(limit, DateTime.UtcNow.Ticks, 6).Where(Function(h) Not IsHiddenApp(h.Key)).ToList()
            If hits.Count > 0 Then
                Dim h = hits(0)
                Dim note = AppKnowledge.Find(h.Key)
                Notify(h.Key & " wrote " & Fmt.Bytes(h.Value) & " in the last hour",
                       If(note IsNot Nothing, note.Friendly & ". ", "") & "Click to see what writes." & If(hits.Count > 1, " (" & (hits.Count - 1) & " more)", ""), ToolTipIcon.Warning)
                _pendingPage = 1
            End If
        End Sub

        Private _pendingPage As Integer = -1

        ''' <summary>With "Hide System" on, Windows' own writes don't count for the write alerts either.</summary>
        Private Function IsHiddenApp(app As String) As Boolean
            Return _state.Settings.HideSystem AndAlso (app = "System" OrElse app = "System Idle")
        End Function

        Private Async Function OnDiskTickAsync() As Task
            ' temperature every 10 minutes (Windows' counters, cheap); everything, with smartctl, every 6 hours or after midnight
            Dim t As Integer = _state.Settings.AlertTemperature
            If _state.Settings.AlertsEnabled AndAlso t > 0 Then
                Try
                    Dim quick = Await Task.Run(Function() DiskQueries.ReadWindows())
                    For Each d In quick.Where(Function(x) x.TemperatureC >= t)
                        Dim last As DateTime
                        If Not _tempAlerted.TryGetValue(d.Number, last) OrElse (DateTime.Now - last).TotalHours >= 2 Then
                            _tempAlerted(d.Number) = DateTime.Now
                            Notify("Disk " & d.Number & " is hot: " & d.TemperatureC & " °C", d.Model & ". Heat shortens its life - check cooling.", ToolTipIcon.Warning)
                        End If
                    Next
                Catch ex As Exception
                    Log.Write("Temperature check failed", ex)
                End Try
            End If
            If (DateTime.Now - _lastDiskRead).TotalHours >= 6 OrElse _lastDiskRead.Date <> DateTime.Today Then
                If _repair.IsBusy Then Return
                Dim warnings = Await _state.LoadDisksAsync()
                _lastDiskRead = DateTime.Now
                ShowHealthWarnings(warnings)
                UpdateTrayIcon()
                _state.History.Prune(_state.Settings.KeepHistoryDays, DateTime.Today)
            End If
        End Function

        Private Sub ShowHealthWarnings(warnings As List(Of String))
            If warnings.Count = 0 OrElse Not _state.Settings.AlertsEnabled OrElse Not _state.Settings.AlertHealthDrop Then Return
            Notify("Disk health changed", String.Join(vbCrLf, warnings.Take(3)), ToolTipIcon.Warning)
            _pendingPage = 0
        End Sub

        Private Sub UpdateTrayIcon()
            Dim worst = If(_state.Disks.Count = 0, HealthLevel.Unknown, _state.Disks.Max(Function(d) d.Level))
            Dim txt As String = "DiskSentry - " & If(worst = HealthLevel.Unknown, "disks not read", If(worst = HealthLevel.Good, "all disks OK", "a disk needs attention"))
            _tray.Text = If(txt.Length > 63, txt.Substring(0, 63), txt)
        End Sub

        Private Sub Notify(title As String, text As String, icon As ToolTipIcon)
            Try
                _tray.BalloonTipTitle = If(title.Length > 63, title.Substring(0, 63), title)
                _tray.BalloonTipText = If(text.Length > 255, text.Substring(0, 255), text)
                _tray.BalloonTipIcon = icon
                _tray.ShowBalloonTip(10000)
                Log.Write("Alert: " & title & " - " & text)
            Catch ex As Exception
                Log.Write("Alert failed", ex)
            End Try
        End Sub

        Private Sub ShowFromTray()
            If Not Visible Then
                StartInTray = False
                Show()
            End If
            If WindowState = FormWindowState.Minimized Then WindowState = FormWindowState.Normal
            Activate()
            If _pendingPage >= 0 Then
                _nav.SelectedIndex = _pendingPage
                _pendingPage = -1
            End If
        End Sub

        Private Sub ExitApp()
            _exiting = True
            Close()
        End Sub

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            If Not _exiting AndAlso e.CloseReason = CloseReason.UserClosing AndAlso _state.Settings.CloseToTray AndAlso SelfTestDir = "" Then
                e.Cancel = True
                Hide()
                If Not _trayHintShown Then
                    _trayHintShown = True
                    Notify("DiskSentry keeps running in the tray", "It keeps recording which programs write. Right-click the icon to exit.", ToolTipIcon.Info)
                End If
                Return
            End If
            If _repair.IsBusy AndAlso Not _exiting AndAlso SelfTestDir = "" AndAlso
               MessageBox.Show(Me, "A check is still running. Stop it and exit?", "DiskSentry", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
                e.Cancel = True
                Return
            End If
            _exiting = True
            Try
                _repair.CancelWork()
                _flushTimer.Stop() : _alertTimer.Stop() : _diskTimer.Stop()
                _state.StopMonitor()
                _tray.Visible = False
                _showEvent?.Set()
            Catch ex As Exception
                Log.Write("Closing", ex)
            End Try
            MyBase.OnFormClosing(e)
        End Sub

        ' ---------------- report ----------------

        Private Async Sub ExportReport(sender As Object, e As EventArgs)
            Using sfd As New SaveFileDialog With {.Filter = "Web page (*.html)|*.html", .Title = "Export a DiskSentry report",
                                                   .FileName = "DiskSentry report " & DateTime.Now.ToString("yyyy-MM-dd") & ".html",
                                                   .InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop)}
                If sfd.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    If Not _state.AdviceLoaded Then Await _state.LoadAdviceAsync()
                    File.WriteAllText(sfd.FileName, BuildReport(), New System.Text.UTF8Encoding(False))
                    SetStatus("Report saved: " & sfd.FileName)
                    System.Diagnostics.Process.Start(New System.Diagnostics.ProcessStartInfo(sfd.FileName) With {.UseShellExecute = True})
                Catch ex As Exception
                    Log.Write("Export failed", ex)
                    MessageBox.Show(Me, "The report could not be saved: " & ex.Message, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End Try
            End Using
        End Sub

        Private Function BuildReport() As String
            Dim days = _state.LastDays(7)
            Dim fc As New Dictionary(Of String, WearForecast)
            For Each d In _state.Disks
                fc(d.Key) = _state.Forecast(d)
            Next
            Return HtmlReport.Build(Updater.CurrentVersion().ToString(), Environment.MachineName, _state.Disks, fc,
                                    WriteHistoryStore.Totals(days), Math.Max(1, AppState.DaysWithData(days)), _state.Advice)
        End Function

        ' ---------------- updates ----------------

        Private Async Function CheckUpdatesAsync(manual As Boolean) As Task
            Try
                If manual Then SetStatus("Checking for updates...")
                Dim info = Await Updater.GetLatestAsync()
                If info IsNot Nothing AndAlso UpdateLogic.IsNewer(info.Version, Updater.CurrentVersion()) Then
                    _update = info
                    _bannerText.Text = "DiskSentry " & info.Version.ToString() & " is available (you have " & Updater.CurrentVersion().ToString() & ")."
                    _banner.Visible = True
                    If manual Then SetStatus("An update is available")
                ElseIf manual Then
                    SetStatus("DiskSentry is up to date")
                    MessageBox.Show(Me, "You have the newest version (" & Updater.CurrentVersion().ToString() & ").", "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Information)
                End If
            Catch ex As Exception
                Log.Write("Update check failed", ex)
                If manual Then
                    SetStatus("Update check failed")
                    MessageBox.Show(Me, "Could not check for updates: " & ex.Message, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End If
            End Try
        End Function

        Private Async Function InstallUpdateAsync() As Task
            If _update Is Nothing Then Return
            Try
                SetStatus("Downloading the update...")
                Dim exe As String = Await Updater.DownloadAsync(_update, Sub(p) SetStatus("Downloading the update... " & p & "%"))
                If MessageBox.Show(Me, "The update is downloaded and checked. DiskSentry will close and start again.", "DiskSentry",
                                   MessageBoxButtons.OKCancel, MessageBoxIcon.Information) <> DialogResult.OK Then Return
                _exiting = True
                _state.StopMonitor()
                Updater.ApplyAndRestart(exe)
                Close()
            Catch ex As Exception
                Log.Write("Update failed", ex)
                SetStatus("Update failed")
                If MessageBox.Show(Me, "The update could not be installed: " & ex.Message & vbCrLf & vbCrLf & "Open the releases page to download it yourself?",
                                   "DiskSentry", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) = DialogResult.Yes Then FixRunner.OpenUrl(Updater.ReleasesPage)
            End Try
        End Function

        ' ---------------- self-test (used by the CI screenshot workflow) ----------------

        Private Async Function RunSelfTestAsync() As Task
            Dim lines As New List(Of String)
            Dim say = Sub(t As String)
                          lines.Add(DateTime.Now.ToString("HH:mm:ss") & "  " & t)
                          Log.Write("Self-test: " & t)
                      End Sub
            Try
                IO.Directory.CreateDirectory(SelfTestDir)
                say("version " & Updater.CurrentVersion().ToString() & ", display scale " & Ui.Factor)
                say("monitor running: " & _state.Monitor.IsRunning & " " & _state.Monitor.LastError)
                For Each d In _state.Disks
                    say("disk " & d.Number & ": " & d.Model & " | " & d.KindText & " | " & Fmt.Bytes(d.SizeBytes) & " | health " & d.HealthPercent & " | temp " & d.TemperatureC &
                        " | written " & Fmt.DecimalTb(d.WrittenBytes) & " | " & Fmt.LevelText(d.Level) & " | smart " & d.SmartAvailable & " " & d.SmartError & " | " & String.Join(" / ", d.Problems))
                Next
                ' smartctl download, then the disks again with full SMART
                If SmartTool.Find() = "" Then
                    Try
                        Dim exe = Await SmartTool.DownloadAsync(Sub(s) say("smartctl: " & s), CancellationToken.None)
                        say("smartctl at " & exe)
                        Await _state.LoadDisksAsync()
                        For Each d In _state.Disks
                            say("disk " & d.Number & " with smartctl: smart " & d.SmartAvailable & ", " & d.Attributes.Count & " attributes, health " & d.HealthPercent & ", written " & Fmt.DecimalTb(d.WrittenBytes) & " " & d.SmartError)
                        Next
                    Catch ex As Exception
                        say("smartctl download FAILED: " & ex.Message)
                    End Try
                End If

                ' write something so the history and the live view have data
                Dim tmp = Path.Combine(Path.GetTempPath(), "disksentry-selftest.bin")
                Await Task.Run(Sub()
                                   Dim buf(1024 * 1024 - 1) As Byte
                                   Using fs As New FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)
                                       For i As Integer = 1 To 64
                                           fs.Write(buf, 0, buf.Length)
                                       Next
                                   End Using
                               End Sub)
                Await Task.Delay(4000)
                Try
                    File.Delete(tmp)
                Catch
                End Try

                Dim names = {"1-disks", "2-what-writes", "3-wear", "4-reduce-writes", "5-check-repair", "6-settings"}
                For i As Integer = 0 To names.Length - 1
                    If i = 1 Then _writers.SetRangeForTest(0)
                    _nav.SelectedIndex = i
                    If i = 3 Then Await _fix.ScanAsync()
                    Await Task.Delay(2500)
                    Snap(Me, Path.Combine(SelfTestDir, names(i) & ".png"))
                    If i = 0 Then
                        _disks.ScrollToEnd()
                        Await Task.Delay(800)
                        Snap(Me, Path.Combine(SelfTestDir, "1b-disk-smart.png"))
                    ElseIf i = 1 Then
                        say("live: " & _writers.TestSummary())
                        _state.FlushHistory()
                        _writers.SetRangeForTest(1)
                        Await Task.Delay(1500)
                        say("today: " & _writers.TestSummary())
                        Snap(Me, Path.Combine(SelfTestDir, "2b-what-writes-today.png"))
                    End If
                Next
                say("advice: " & String.Join(" | ", _state.Advice.Select(Function(a) a.Id & If(a.IsApplied, " (ok)", ""))))
                File.WriteAllText(Path.Combine(SelfTestDir, "report.html"), BuildReport())
                say("done")
            Catch ex As Exception
                say("ERROR: " & ex.ToString())
            End Try
            Try
                IO.File.WriteAllLines(Path.Combine(SelfTestDir, "selftest.txt"), lines)
            Catch
            End Try
        End Function

        Private Shared Sub Snap(f As Form, path As String)
            Try
                Using bmp As New Bitmap(f.Width, f.Height)
                    f.DrawToBitmap(bmp, New Rectangle(0, 0, f.Width, f.Height))
                    bmp.Save(path, Imaging.ImageFormat.Png)
                End Using
            Catch ex As Exception
                Log.Write("Screenshot failed", ex)
            End Try
        End Sub
    End Class
End Namespace
