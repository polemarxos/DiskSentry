Option Strict Off

Imports System.Drawing
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace DiskSentry

    Public Class SettingsPage
        Inherits Panel

        Private ReadOnly _state As AppState
        Private ReadOnly _stack As FlowLayoutPanel
        Private _loading As Boolean
        Private ReadOnly _theme As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = Ui.Dpx(180)}
        Private ReadOnly _monitor As New CheckBox With {.Text = "Record which programs write to the disks (needed for the history and alerts)", .AutoSize = True}
        Private ReadOnly _tray As New CheckBox With {.Text = "Keep running in the tray when the window is closed", .AutoSize = True}
        Private ReadOnly _autostart As New CheckBox With {.Text = "Start with Windows (in the tray)", .AutoSize = True}
        Private ReadOnly _updates As New CheckBox With {.Text = "Check for updates when DiskSentry starts", .AutoSize = True}
        Private ReadOnly _alerts As New CheckBox With {.Text = "Show tray alerts", .AutoSize = True}
        Private ReadOnly _appGb As New NumericUpDown With {.Minimum = 0.5D, .Maximum = 1000, .DecimalPlaces = 1, .Increment = 0.5D, .Width = Ui.Dpx(80)}
        Private ReadOnly _diskGb As New NumericUpDown With {.Minimum = 1, .Maximum = 100000, .Width = Ui.Dpx(80)}
        Private ReadOnly _healthDrop As New CheckBox With {.Text = "when a disk's health % drops or it gets a warning", .AutoSize = True}
        Private ReadOnly _temp As New NumericUpDown With {.Minimum = 0, .Maximum = 100, .Width = Ui.Dpx(80)}
        Private ReadOnly _keep As New NumericUpDown With {.Minimum = 30, .Maximum = 3650, .Width = Ui.Dpx(80)}
        Private ReadOnly _smart As Label
        Private ReadOnly _alertDisks As New CheckedListBox With {.Width = Ui.Dpx(420), .Height = Ui.Dpx(90), .CheckOnClick = True, .BorderStyle = BorderStyle.FixedSingle, .IntegralHeight = False}
        Private ReadOnly _ignored As New ListBox With {.Width = Ui.Dpx(260), .Height = Ui.Dpx(110), .BorderStyle = BorderStyle.FixedSingle, .IntegralHeight = False, .Sorted = True}
        Private ReadOnly _addApp As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDown, .Width = Ui.Dpx(220)}

        Public Sub New(state As AppState)
            _state = state
            Dock = DockStyle.Fill
            _stack = Ui.Stack()
            Controls.Add(_stack)
            _theme.Items.AddRange({"Follow Windows", "Light", "Dark"})

            Section("Appearance")
            Row(Ui.Lbl("Theme"), _theme, Ui.Lbl("(applies after a restart of DiskSentry)", Ui.FontSmall, "muted"))
            Section("Running")
            Row(_monitor)
            Row(_tray)
            Row(_autostart)
            Row(_updates)
            Section("Alerts")
            Row(_alerts)
            Row(Ui.Lbl("when one program writes more than"), _appGb, Ui.Lbl("GB in an hour"))
            Row(Ui.Lbl("when one disk gets more than"), _diskGb, Ui.Lbl("GB written in a day"))
            Row(_healthDrop)
            Row(Ui.Lbl("when a disk is hotter than"), _temp, Ui.Lbl("°C  (0 = off)"))
            Row(Ui.Lbl("Write alerts for these disks (untick a disk to get no write alerts for it):", Ui.FontBody))
            Row(_alertDisks)
            Row(Ui.Lbl("Never alert about these programs:", Ui.FontBody))
            Dim bAdd = Ui.Btn("Add", ButtonKind.Neutral, 70)
            Dim bRemove = Ui.Btn("Remove", ButtonKind.Neutral, 90)
            Dim side As New FlowLayoutPanel With {.FlowDirection = FlowDirection.TopDown, .AutoSize = True, .WrapContents = False, .Tag = "card"}
            Dim addRow As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Tag = "card", .Margin = Padding.Empty}
            addRow.Controls.AddRange({_addApp, bAdd})
            side.Controls.AddRange({addRow, bRemove, Ui.Lbl("System never alerts. Tip: right-click a program on" & vbCrLf & """What writes"" to add it here.", Ui.FontSmall, "muted")})
            Row(_ignored, side)
            AddHandler bAdd.Click, Sub() AddIgnored(_addApp.Text)
            AddHandler _addApp.KeyDown, Sub(s, e)
                                            If e.KeyCode = Keys.Enter Then
                                                AddIgnored(_addApp.Text)
                                                e.SuppressKeyPress = True
                                            End If
                                        End Sub
            AddHandler bRemove.Click, Sub()
                                          If _ignored.SelectedItem Is Nothing Then Return
                                          _state.Settings.AlertIgnoreApps.RemoveAll(Function(a) String.Equals(a, CStr(_ignored.SelectedItem), StringComparison.OrdinalIgnoreCase))
                                          _state.Settings.Save()
                                          FillIgnored()
                                      End Sub
            AddHandler _alertDisks.ItemCheck, Sub(s, e)
                                                  If _loading Then Return
                                                  Dim key As String = DirectCast(_alertDisks.Items(e.Index), DiskChoice).Key
                                                  _state.Settings.AlertIgnoreDisks.RemoveAll(Function(k) String.Equals(k, key, StringComparison.OrdinalIgnoreCase))
                                                  If e.NewValue = CheckState.Unchecked Then _state.Settings.AlertIgnoreDisks.Add(key)
                                                  _state.Settings.Save()
                                              End Sub
            AddHandler _state.DisksChanged, Sub() FillDisks()
            Section("History")
            Row(Ui.Lbl("Keep the write history for"), _keep, Ui.Lbl("days"))
            Dim bData = Ui.Btn("Open data folder", ButtonKind.Neutral)
            Dim bTools = Ui.Btn("Open tools folder", ButtonKind.Neutral)
            Dim bClear = Ui.Btn("Delete write history...", ButtonKind.DangerOutline)
            Row(bData, bTools, bClear)
            AddHandler bData.Click, Sub() FixRunner.OpenFolder(AppSettings.DataFolder())
            AddHandler bTools.Click, Sub() FixRunner.OpenFolder(AppSettings.ToolsFolder())
            AddHandler bClear.Click, Sub() ClearHistory()
            Section("smartctl (full SMART data)")
            _smart = Ui.Lbl("", Ui.FontBody)
            Dim bSmart = Ui.Btn("Download / update smartctl", ButtonKind.Neutral)
            Row(_smart)
            Row(bSmart)
            AddHandler bSmart.Click, Async Sub() Await UpdateSmartAsync(bSmart)
            Section("About")
            Dim link As New LinkLabel With {.Text = "github.com/polemarxos/DiskSentry", .AutoSize = True}
            AddHandler link.LinkClicked, Sub() FixRunner.OpenUrl("https://github.com/" & Updater.Repo)
            Row(Ui.Lbl("DiskSentry " & Updater.CurrentVersion().ToString() & "  -  smartctl is part of smartmontools (GPL), downloaded from its official releases."))
            Row(link)

            LoadValues()
            For Each c In New Control() {_theme, _monitor, _tray, _updates, _alerts, _appGb, _diskGb, _healthDrop, _temp, _keep}
                If TypeOf c Is CheckBox Then AddHandler DirectCast(c, CheckBox).CheckedChanged, Sub() SaveValues()
                If TypeOf c Is NumericUpDown Then AddHandler DirectCast(c, NumericUpDown).ValueChanged, Sub() SaveValues()
                If TypeOf c Is ComboBox Then AddHandler DirectCast(c, ComboBox).SelectedIndexChanged, Sub() SaveValues()
            Next
            AddHandler _autostart.CheckedChanged, Sub() SetAutostart()
            AddHandler VisibleChanged, Sub()
                                           If Visible Then
                                               UpdateSmartText()
                                               FillIgnored()
                                           End If
                                       End Sub
        End Sub

        Public Event MonitorSettingChanged As EventHandler

        Private Class DiskChoice
            Public Key As String = ""
            Public Text As String = ""
            Public Overrides Function ToString() As String
                Return Text
            End Function
        End Class

        Private Sub FillDisks()
            _loading = True
            _alertDisks.Items.Clear()
            For Each d In _state.Disks
                Dim i = _alertDisks.Items.Add(New DiskChoice With {.Key = d.Key, .Text = d.Title & "  -  " & d.KindText})
                _alertDisks.SetItemChecked(i, Not _state.Settings.AlertIgnoreDisks.Contains(d.Key, StringComparer.OrdinalIgnoreCase))
            Next
            _alertDisks.Height = Ui.Dpx(8) + Math.Max(2, _alertDisks.Items.Count) * _alertDisks.ItemHeight
            _loading = False
        End Sub

        Private Sub FillIgnored()
            _ignored.Items.Clear()
            For Each a In _state.Settings.AlertIgnoreApps
                _ignored.Items.Add(a)
            Next
            ' suggestions: programs recorded in the last 30 days
            Dim keep = _addApp.Text
            _addApp.Items.Clear()
            Try
                For Each t In WriteHistoryStore.Totals(_state.LastDays(30)).Take(60)
                    If AlertFilter.IsSystem(t.App) OrElse _state.Settings.AlertIgnoreApps.Contains(t.App, StringComparer.OrdinalIgnoreCase) Then Continue For
                    _addApp.Items.Add(t.App)
                Next
            Catch
            End Try
            _addApp.Text = keep
        End Sub

        Private Sub AddIgnored(app As String)
            app = If(app, "").Trim()
            If app = "" Then Return
            If Not app.Contains("."c) AndAlso Not AlertFilter.IsSystem(app) Then app &= ".exe"
            If Not _state.Settings.AlertIgnoreApps.Contains(app, StringComparer.OrdinalIgnoreCase) Then
                _state.Settings.AlertIgnoreApps.Add(app)
                _state.Settings.Save()
            End If
            _addApp.Text = ""
            FillIgnored()
        End Sub

        Private Sub Section(title As String)
            Dim l = Ui.Lbl(title, Ui.FontSection)
            l.Margin = Ui.DpxPad(0, If(_stack.Controls.Count = 0, 0, 14), 0, 6)
            _stack.Controls.Add(l)
        End Sub

        Private Sub Row(ParamArray cs As Control())
            Dim r As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = Ui.DpxPad(0, 0, 0, 4), .Tag = "card"}
            For Each c In cs
                c.Margin = Ui.DpxPad(0, If(TypeOf c Is Label, 5, 2), 8, 0)
                r.Controls.Add(c)
            Next
            _stack.Controls.Add(r)
        End Sub

        Private Sub LoadValues()
            _loading = True
            Dim s = _state.Settings
            _theme.SelectedIndex = Math.Max(0, Math.Min(2, s.Theme))
            _monitor.Checked = s.MonitorWrites
            _tray.Checked = s.CloseToTray
            _autostart.Checked = s.StartWithWindows
            _updates.Checked = s.CheckForUpdates
            _alerts.Checked = s.AlertsEnabled
            _appGb.Value = CDec(Math.Max(0.5, Math.Min(1000, s.AlertAppGbPerHour)))
            _diskGb.Value = CDec(Math.Max(1, Math.Min(100000, s.AlertDiskGbPerDay)))
            _healthDrop.Checked = s.AlertHealthDrop
            _temp.Value = s.AlertTemperature
            _keep.Value = s.KeepHistoryDays
            _loading = False
            UpdateSmartText()
        End Sub

        Private Sub SaveValues()
            If _loading Then Return
            Dim s = _state.Settings
            Dim monitorBefore = s.MonitorWrites
            s.Theme = _theme.SelectedIndex
            s.MonitorWrites = _monitor.Checked
            s.CloseToTray = _tray.Checked
            s.CheckForUpdates = _updates.Checked
            s.AlertsEnabled = _alerts.Checked
            s.AlertAppGbPerHour = CDbl(_appGb.Value)
            s.AlertDiskGbPerDay = CDbl(_diskGb.Value)
            s.AlertHealthDrop = _healthDrop.Checked
            s.AlertTemperature = CInt(_temp.Value)
            s.KeepHistoryDays = CInt(_keep.Value)
            s.Save()
            If monitorBefore <> s.MonitorWrites Then RaiseEvent MonitorSettingChanged(Me, EventArgs.Empty)
        End Sub

        Private Sub SetAutostart()
            If _loading Then Return
            Dim err = Autostart.SetOn(_autostart.Checked)
            If err <> "" Then
                MessageBox.Show(Me, "Could not change the Windows start-up task: " & err, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                _loading = True
                _autostart.Checked = Not _autostart.Checked
                _loading = False
                Return
            End If
            _state.Settings.StartWithWindows = _autostart.Checked
            If _autostart.Checked Then _tray.Checked = True
            _state.Settings.Save()
        End Sub

        ''' <summary>The start-up task can be removed outside DiskSentry; show what is really there.</summary>
        Public Sub SyncAutostart()
            Dim really As Boolean = Autostart.IsOn()
            If really <> _state.Settings.StartWithWindows Then
                _state.Settings.StartWithWindows = really
                _state.Settings.Save()
                _loading = True
                _autostart.Checked = really
                _loading = False
            End If
        End Sub

        Private Sub UpdateSmartText()
            Dim p = SmartTool.Find()
            _smart.Text = If(p = "", "Not installed. Windows' own data is used (less detail).", "Using " & p)
        End Sub

        Private Async Function UpdateSmartAsync(b As Button) As Task
            If MessageBox.Show(Me, "Download the newest smartmontools from its official GitHub releases into the tools folder?", "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
            b.Enabled = False
            Try
                Await SmartTool.DownloadAsync(Sub(s) Ui.Status(Me, s), CancellationToken.None)
                UpdateSmartText()
                Await _state.LoadDisksAsync()
            Catch ex As Exception
                MessageBox.Show(Me, "Download failed: " & ex.Message, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Finally
                b.Enabled = True
            End Try
        End Function

        Private Sub ClearHistory()
            If MessageBox.Show(Me, "Delete the recorded write history (which programs wrote how much)? The disks' wear history is kept.", "DiskSentry",
                               MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
            Try
                _state.Ledger.Take()
                _state.History.Clear()
                _state.Live.Clear()
                Ui.Status(Me, "Write history deleted")
            Catch ex As Exception
                MessageBox.Show(Me, "Could not delete: " & ex.Message, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
        End Sub
    End Class
End Namespace
