Option Strict Off

Imports System.Drawing
Imports System.IO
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
                                           If Visible Then UpdateSmartText()
                                       End Sub
        End Sub

        Public Event MonitorSettingChanged As EventHandler

        Private Sub Section(title As String)
            Dim l = Ui.Lbl(title, Ui.FontSection)
            l.Margin = Ui.DpxPad(0, If(_stack.Controls.Count = 0, 0, 14), 0, 6)
            _stack.Controls.Add(l)
        End Sub

        Private Sub Row(ParamArray cs As Control())
            Dim r As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = Ui.DpxPad(0, 0, 0, 4), .BackColor = Color.Transparent}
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
