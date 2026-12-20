Option Strict Off

Imports System.Collections.Generic
Imports System.Drawing
Imports System.Globalization
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace DiskSentry

    ''' <summary>The disks: health, wear, temperature and every SMART value explained.</summary>
    Public Class DisksPage
        Inherits Panel

        Private ReadOnly _state As AppState
        Private ReadOnly _list As BufferedListView
        Private ReadOnly _detail As FlowLayoutPanel
        Private ReadOnly _smartBtn As Button
        Private ReadOnly _shortBtn As Button
        Private ReadOnly _longBtn As Button
        Private ReadOnly _tbwBtn As Button
        Private ReadOnly _info As Label
        Private _busy As Boolean

        Public Sub New(state As AppState)
            _state = state
            Dock = DockStyle.Fill

            Dim bar = Ui.Toolbar()
            Dim bRefresh = Ui.Btn("Refresh", ButtonKind.Primary)
            _smartBtn = Ui.Btn("Get full SMART (smartctl)", ButtonKind.Neutral)
            _shortBtn = Ui.Btn("Short self-test", ButtonKind.Neutral)
            _longBtn = Ui.Btn("Long self-test", ButtonKind.Neutral)
            _tbwBtn = Ui.Btn("Rated TBW...", ButtonKind.Neutral)
            _info = Ui.Lbl("", Ui.FontSmall, "muted")
            _info.Margin = Ui.DpxPad(6, 8, 0, 0)
            bar.Controls.AddRange({bRefresh, _smartBtn, _shortBtn, _longBtn, _tbwBtn, _info})
            AddHandler bRefresh.Click, Async Sub() Await RefreshAsync()
            AddHandler _smartBtn.Click, Async Sub() Await GetSmartctlAsync()
            AddHandler _shortBtn.Click, Async Sub() Await SelfTestAsync(False)
            AddHandler _longBtn.Click, Async Sub() Await SelfTestAsync(True)
            AddHandler _tbwBtn.Click, Sub() AskRatedTbw()

            _list = Ui.List("Disk|150", "Model|230", "Type|100", "Size|80", "Health|70", "Errors|60", "Temp.|60", "Written|90", "Status|200")
            AddHandler _list.SelectedIndexChanged, Sub() ShowDetail()
            _detail = Ui.Stack()
            AddHandler _detail.Resize, Sub() Ui.FitStack(_detail)

            Dim split = Ui.Split()
            split.Orientation = Orientation.Horizontal
            split.Panel1.Controls.Add(_list)
            split.Panel2.Controls.Add(_detail)
            AddHandler HandleCreated, Sub()
                                          Try
                                              split.SplitterDistance = Ui.Dpx(170)
                                          Catch
                                          End Try
                                      End Sub
            Controls.Add(split)
            Controls.Add(bar)

            AddHandler _state.DisksChanged, Sub() Fill()
            UpdateButtons()
        End Sub

        Private Function Selected() As DiskInfo
            If _list.SelectedItems.Count = 0 Then Return Nothing
            Return TryCast(_list.SelectedItems(0).Tag, DiskInfo)
        End Function

        Private Sub UpdateButtons()
            Dim has As Boolean = SmartTool.Find() <> ""
            _smartBtn.Visible = Not has
            _shortBtn.Visible = has
            _longBtn.Visible = has
            _shortBtn.Enabled = Not _busy
            _longBtn.Enabled = Not _busy
            _info.Text = If(has, "Full SMART via smartctl", "Health is read straight from the drives. smartctl (free) adds exact units for every maker and the self-tests.")
        End Sub

        Public Async Function RefreshAsync() As Task
            If _busy Then Return
            _busy = True
            UpdateButtons()
            Ui.Status(Me, "Reading the disks...")
            Try
                Await _state.LoadDisksAsync()
                Ui.Status(Me, _state.Disks.Count & " disk(s) read")
            Finally
                _busy = False
                UpdateButtons()
            End Try
        End Function

        Private Sub Fill()
            Dim keep As String = If(Selected()?.Key, "")
            _list.BeginUpdate()
            _list.Items.Clear()
            For Each d In _state.Disks
                Dim it As New ListViewItem(DiskName(d)) With {.Tag = d, .UseItemStyleForSubItems = False}
                it.SubItems.Add(d.Model)
                it.SubItems.Add(d.KindText)
                it.SubItems.Add(Fmt.Bytes(d.SizeBytes))
                it.SubItems.Add(If(d.HealthPercent >= 0, d.HealthPercent & " %", "-"))
                Dim er = it.SubItems.Add(If(d.ErrorCount >= 0, d.ErrorCount.ToString("N0", CultureInfo.InvariantCulture), "-"))
                If d.ErrorCount > 0 Then er.ForeColor = UiTheme.Red
                it.SubItems.Add(If(d.TemperatureC > 0, d.TemperatureC & " °C", "-"))
                it.SubItems.Add(If(d.WrittenBytes >= 0, Fmt.DecimalTb(d.WrittenBytes), "-"))
                Dim st = it.SubItems.Add(Fmt.LevelText(d.Level) & If(d.Problems.Count > 0, " - " & d.Problems.Count & " issue(s)", ""))
                st.ForeColor = Ui.LevelColor(d.Level)
                st.Font = Ui.FontBold
                _list.Items.Add(it)
                If d.Key = keep Then it.Selected = True
            Next
            If _list.SelectedItems.Count = 0 AndAlso _list.Items.Count > 0 Then _list.Items(0).Selected = True
            _list.EndUpdate()
            FitList()
            ShowDetail()
            UpdateButtons()
        End Sub

        ''' <summary>The list takes only the height its rows need; the details get the rest.</summary>
        Private Sub FitList()
            Dim split = TryCast(_list.Parent?.Parent, SplitContainer)
            If split Is Nothing OrElse _list.Items.Count = 0 Then Return
            Dim rowH As Integer = _list.GetItemRect(0).Height
            Dim want As Integer = Ui.Dpx(34) + rowH * _list.Items.Count + Ui.Dpx(8)
            Try
                split.SplitterDistance = Math.Max(Ui.Dpx(100), Math.Min(want, split.Height \ 2))
            Catch
            End Try
        End Sub

        Private Shared Function DiskName(d As DiskInfo) As String
            Return "Disk " & d.Number & If(d.Volumes.Count > 0, "  (" & String.Join(" ", d.Volumes) & ")", "")
        End Function

        Private Sub ShowDetail()
            _detail.SuspendLayout()
            Ui.ClearPanel(_detail)
            Dim d = Selected()
            If d Is Nothing Then
                _detail.Controls.Add(Ui.Lbl(If(_state.DisksLoaded, "No disks found.", "Reading the disks..."), Ui.FontBody, "muted"))
                _detail.ResumeLayout()
                Return
            End If
            Dim w As Integer = Math.Max(300, _detail.ClientSize.Width - Ui.Dpx(60))

            Dim head As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = Ui.DpxPad(0, 0, 0, 8), .Tag = "card"}
            Dim t = Ui.Lbl(d.Title, Ui.FontTitle)
            t.Margin = Ui.DpxPad(0, 0, 12, 0)
            head.Controls.Add(t)
            head.Controls.Add(Ui.Pill(Fmt.LevelText(d.Level), Ui.LevelColor(d.Level)))
            _detail.Controls.Add(head)

            Dim g As New TableLayoutPanel With {.ColumnCount = 4, .AutoSize = True, .Width = w, .Margin = Ui.DpxPad(0, 0, 0, 10), .Tag = "card"}
            g.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, Ui.Dpx(150)))
            g.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            g.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, Ui.Dpx(150)))
            g.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
            Dim facts As New List(Of (String, String)) From {
                ("Type", d.KindText & If(d.Bus <> "" AndAlso Not d.KindText.Contains(d.Bus), " (" & d.Bus & ")", "")),
                ("Size", Fmt.Bytes(d.SizeBytes)),
                ("Health left", If(d.HealthPercent >= 0, d.HealthPercent & " %", If(d.IsSsd, "not reported", "- (hard disk)"))),
                ("Windows says", If(d.WindowsHealth <> "", d.WindowsHealth, "-")),
                ("Written (lifetime)", Fmt.DecimalTb(d.WrittenBytes)),
                ("Read (lifetime)", Fmt.DecimalTb(d.ReadBytes)),
                ("Temperature", If(d.TemperatureC > 0, d.TemperatureC & " °C" & If(d.MaxTemperatureC > 0, " (highest " & d.MaxTemperatureC & " °C)", ""), "-")),
                ("Powered on", Fmt.Hours(d.PowerOnHours)),
                ("Power cycles", If(d.PowerCycles >= 0, d.PowerCycles.ToString("N0", CultureInfo.InvariantCulture), "-")),
                ("Unsafe shutdowns", If(d.UnsafeShutdowns >= 0, d.UnsafeShutdowns.ToString("N0", CultureInfo.InvariantCulture), "-")),
                ("Errors (uncorrected)", If(d.ErrorCount >= 0, d.ErrorCount.ToString("N0", CultureInfo.InvariantCulture) & If(d.ErrorCount = 0, " (none)", ""), "-")),
                ("Data read from", If(d.SmartSource = "", "Windows", If(d.SmartSource = "smartctl", "smartctl", "the drive itself (SMART)"))),
                ("Serial number", If(d.Serial <> "", d.Serial, "-")),
                ("Firmware", If(d.Firmware <> "", d.Firmware, "-")),
                ("Drives", If(d.Volumes.Count > 0, String.Join(" ", d.Volumes), "-")),
                ("Rated endurance", If(_state.Settings.RatedTbwBytes(d.Key) > 0, Fmt.DecimalTb(_state.Settings.RatedTbwBytes(d.Key)), If(d.IsSsd, "not set (Rated TBW...)", "-")))}
            For i As Integer = 0 To facts.Count - 1
                Dim k = Ui.Lbl(facts(i).Item1, Ui.FontSmall, "muted")
                Dim v = Ui.Lbl(facts(i).Item2, Ui.FontBold)
                g.Controls.Add(k, (i Mod 2) * 2, i \ 2)
                g.Controls.Add(v, (i Mod 2) * 2 + 1, i \ 2)
            Next
            _detail.Controls.Add(g)

            If d.Problems.Count > 0 Then
                _detail.Controls.Add(Ui.Lbl("What needs attention", Ui.FontSection))
                For Each p In d.Problems
                    Dim l = Ui.Para(ChrW(&H2022) & "  " & p, w, Ui.FontBody)
                    l.ForeColor = Ui.LevelColor(If(p.Contains("now") OrElse p.Contains("FAILED"), HealthLevel.Bad, HealthLevel.Caution))
                    l.Tag = "keep"
                    _detail.Controls.Add(l)
                Next
            ElseIf d.Level = HealthLevel.Good Then
                _detail.Controls.Add(Ui.Para("No problems found. " & If(d.IsSsd, "The SSD reports normal wear and no errors.", "The disk reports no bad or unstable sectors."), w, Ui.FontBody))
            End If

            Dim f = _state.Forecast(d)
            If f.Summary <> "" Then
                _detail.Controls.Add(Ui.Gap(Ui.Dpx(6)))
                _detail.Controls.Add(Ui.Lbl("Life estimate", Ui.FontSection))
                _detail.Controls.Add(Ui.Para(f.Summary, w))
            End If
            For Each n In d.Notes
                _detail.Controls.Add(Ui.Para(n, w, Ui.FontSmall, "muted"))
            Next
            If d.SelfTestLog.Count > 0 Then
                _detail.Controls.Add(Ui.Gap(Ui.Dpx(6)))
                _detail.Controls.Add(Ui.Lbl("Self-tests (newest first)", Ui.FontSection))
                For Each s In d.SelfTestLog
                    _detail.Controls.Add(Ui.Para(s, w, Ui.FontSmall))
                Next
            End If

            If d.Attributes.Count > 0 Then
                _detail.Controls.Add(Ui.Gap(Ui.Dpx(6)))
                _detail.Controls.Add(Ui.Lbl(If(d.IsNvme, "NVMe health log", "SMART attributes"), Ui.FontSection))
                Dim lv = If(d.IsNvme, Ui.List("Value|260", "Raw|200", "Meaning|520"), Ui.List("ID|50", "Attribute|230", "Value|60", "Worst|60", "Thresh.|60", "Raw|170", "Meaning|520"))
                lv.Dock = DockStyle.None
                lv.Width = w
                lv.Height = Ui.Dpx(30) + d.Attributes.Count * Ui.Dpx(24)
                lv.Scrollable = False
                For Each a In d.Attributes
                    Dim it As ListViewItem
                    If d.IsNvme Then
                        it = New ListViewItem(a.Name)
                        it.SubItems.Add(a.RawText)
                    Else
                        it = New ListViewItem(a.Id.ToString(CultureInfo.InvariantCulture))
                        it.SubItems.Add(a.Name)
                        it.SubItems.Add(If(a.Value >= 0, a.Value.ToString(CultureInfo.InvariantCulture), ""))
                        it.SubItems.Add(If(a.Worst >= 0, a.Worst.ToString(CultureInfo.InvariantCulture), ""))
                        it.SubItems.Add(If(a.Threshold >= 0, a.Threshold.ToString(CultureInfo.InvariantCulture), ""))
                        it.SubItems.Add(a.RawText)
                    End If
                    it.SubItems.Add(a.Meaning)
                    If a.Level <> HealthLevel.Good Then it.ForeColor = Ui.LevelColor(a.Level)
                    lv.Items.Add(it)
                Next
                _detail.Controls.Add(lv)
            ElseIf d.SmartError <> "" Then
                _detail.Controls.Add(Ui.Para("smartctl: " & d.SmartError, w, Ui.FontSmall, "muted"))
            End If
            UiTheme.Apply(_detail)
            _detail.ResumeLayout()
        End Sub

        ' ---------------- actions ----------------

        Private Async Function GetSmartctlAsync() As Task
            Dim how As String = If(SmartTool.Has7Zip, "It is unpacked with your 7-Zip, nothing is installed.",
                                   "7-Zip isn't installed, so the official smartmontools installer runs silently into the tools folder (it then shows in Apps & features, where you can remove it).")
            If MessageBox.Show(Me, "DiskSentry will download smartmontools (free, open source, about 2 MB) from its official GitHub page into the ""tools"" folder next to DiskSentry.exe, and check the download." &
                               vbCrLf & vbCrLf & how & vbCrLf & vbCrLf & "Download it now?", "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
            _smartBtn.Enabled = False
            Try
                Await SmartTool.DownloadAsync(Sub(s) Ui.Status(Me, s), CancellationToken.None)
                Await RefreshAsync()
            Catch ex As Exception
                Log.Write("smartctl download failed", ex)
                MessageBox.Show(Me, "smartctl could not be downloaded: " & ex.Message, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Ui.Status(Me, "smartctl download failed")
            Finally
                _smartBtn.Enabled = True
                UpdateButtons()
            End Try
        End Function

        Private Async Function SelfTestAsync(longTest As Boolean) As Task
            Dim d = Selected()
            If d Is Nothing Then Return
            Dim text As String = If(longTest, "The long self-test reads the whole disk inside the drive itself. It takes from about an hour to several hours for big hard disks.",
                                              "The short self-test checks the drive's electronics and a sample of the surface. It takes about 2 minutes.")
            If MessageBox.Show(Me, text & " You can keep using the PC; the result appears under ""Self-tests"" after a Refresh." & vbCrLf & vbCrLf & "Start it on " & d.Title & "?",
                               "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
            Dim r = Await SmartTool.StartSelfTestAsync(d.Number, DiskQueries.DeviceTypeFor(d), longTest, CancellationToken.None)
            Dim ok As Boolean = r.ExitCode = 0 OrElse r.Output.IndexOf("has begun", StringComparison.OrdinalIgnoreCase) >= 0
            Ui.Status(Me, If(ok, "Self-test started on disk " & d.Number, "Self-test could not start"))
            If Not ok Then MessageBox.Show(Me, "The disk did not start the test:" & vbCrLf & vbCrLf & r.Output.Trim(), "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Information)
        End Function

        Private Sub AskRatedTbw()
            Dim d = Selected()
            If d Is Nothing Then Return
            If Not d.IsSsd Then
                MessageBox.Show(Me, "Rated TBW (terabytes written) is an SSD rating. Hard disks don't have one.", "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            Dim cur As Double = 0
            _state.Settings.RatedTbw.TryGetValue(d.Key, cur)
            Dim s = Microsoft.VisualBasic.Interaction.InputBox("Rated endurance (TBW) of " & d.Model & " in TB, from the maker's spec sheet or warranty." & vbCrLf & vbCrLf &
                                                               "Typical: 300-600 TB for a 1 TB consumer SSD, 1200 TB for a 2 TB Samsung 990 Pro." & vbCrLf & "Leave empty to remove.",
                                                               "DiskSentry", If(cur > 0, cur.ToString(CultureInfo.InvariantCulture), ""))
            If s Is Nothing Then Return
            s = s.Trim().Replace(",", ".")
            Dim v As Double
            If s = "" Then
                ' InputBox gives "" for Cancel too, so only remove after asking
                If cur <= 0 OrElse MessageBox.Show(Me, "Remove the rated TBW of " & d.Model & "?", "DiskSentry", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then Return
                _state.Settings.RatedTbw.Remove(d.Key)
            ElseIf Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, v) AndAlso v > 0 AndAlso v < 1000000 Then
                _state.Settings.RatedTbw(d.Key) = v
            Else
                MessageBox.Show(Me, "Please enter a number of terabytes, like 600.", "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Information)
                Return
            End If
            _state.Settings.Save()
            ShowDetail()
        End Sub

        Public Sub ScrollToEnd()
            If _detail.Controls.Count > 0 Then _detail.ScrollControlIntoView(_detail.Controls(_detail.Controls.Count - 1))
        End Sub
    End Class
End Namespace
