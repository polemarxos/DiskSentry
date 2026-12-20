Option Strict Off

Imports System.Drawing
Imports System.Globalization
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace DiskSentry

    ''' <summary>File system check and repair (chkdsk), TRIM / defragment, read-only surface scan.</summary>
    Public Class RepairPage
        Inherits Panel

        Private ReadOnly _state As AppState
        Private ReadOnly _list As BufferedListView
        Private ReadOnly _check As Button, _fix As Button, _opt As Button, _analyze As Button, _scan As Button, _cancel As Button
        Private ReadOnly _result As Label
        Private ReadOnly _progress As New ProgressBar With {.Dock = DockStyle.Top, .Height = Ui.Dpx(6), .Visible = False, .Style = ProgressBarStyle.Continuous}
        Private ReadOnly _out As New TextBox With {.Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Vertical, .Dock = DockStyle.Fill, .Font = Ui.FontMono, .WordWrap = True, .BorderStyle = BorderStyle.None}
        Private _cts As CancellationTokenSource

        Public Sub New(state As AppState)
            _state = state
            Dock = DockStyle.Fill
            _list = Ui.List("Drive|70", "Name|170", "File system|90", "Size|90", "Free|90", "Disk|80", "Type|120")
            _list.Dock = DockStyle.Top
            _list.Height = Ui.Dpx(150)
            AddHandler _list.SelectedIndexChanged, Sub() UpdateButtons()

            Dim bar = Ui.Toolbar()
            _check = Ui.Btn("Check (read-only)", ButtonKind.Primary)
            _fix = Ui.Btn("Fix errors", ButtonKind.Neutral)
            _opt = Ui.Btn("Optimize", ButtonKind.Neutral, 150)
            _analyze = Ui.Btn("Analyze", ButtonKind.Neutral)
            _scan = Ui.Btn("Surface scan (disk)", ButtonKind.Neutral)
            _cancel = Ui.Btn("Stop", ButtonKind.DangerOutline)
            _cancel.Enabled = False
            bar.Controls.AddRange({_check, _fix, _opt, _analyze, _scan, _cancel})
            AddHandler _check.Click, Async Sub() Await ChkdskAsync(False)
            AddHandler _fix.Click, Async Sub() Await ChkdskAsync(True)
            AddHandler _opt.Click, Async Sub() Await OptimizeAsync(False)
            AddHandler _analyze.Click, Async Sub() Await OptimizeAsync(True)
            AddHandler _scan.Click, Async Sub() Await SurfaceAsync()
            AddHandler _cancel.Click, Sub() _cts?.Cancel()

            Dim res As New Panel With {.Dock = DockStyle.Top, .Height = Ui.Dpx(54), .Padding = Ui.DpxPad(16, 8, 16, 6), .Tag = "card"}
            _result = Ui.Lbl("Pick a drive, then a check. ""Check"" only reads; ""Fix errors"" repairs the file system (for the system drive it runs at the next restart).", Ui.FontBody)
            _result.AutoSize = False
            _result.Dock = DockStyle.Fill
            res.Controls.Add(_result)

            Dim outHost As New Panel With {.Dock = DockStyle.Fill, .Padding = Ui.DpxPad(14, 8, 14, 14), .Tag = "card"}
            outHost.Controls.Add(_out)
            Controls.Add(outHost)
            Controls.Add(_progress)
            Controls.Add(res)
            Controls.Add(bar)
            Controls.Add(_list)
            AddHandler _state.DisksChanged, Sub() Fill()
            UpdateButtons()
        End Sub

        Private Function Selected() As VolumeInfo
            If _list.SelectedItems.Count = 0 Then Return Nothing
            Return TryCast(_list.SelectedItems(0).Tag, VolumeInfo)
        End Function

        Private Sub Fill()
            Dim keep As String = If(Selected()?.Letter, "")
            _list.BeginUpdate()
            _list.Items.Clear()
            For Each v In _state.Volumes
                Dim it As New ListViewItem(v.Letter) With {.Tag = v}
                it.SubItems.Add(If(v.Label <> "", v.Label, If(v.IsSystem, "Windows", "")))
                it.SubItems.Add(v.FileSystem)
                it.SubItems.Add(Fmt.Bytes(v.SizeBytes))
                it.SubItems.Add(Fmt.Bytes(v.FreeBytes))
                it.SubItems.Add(If(v.DiskNumber >= 0, "Disk " & v.DiskNumber, "-"))
                Dim d = _state.DiskByNumber(v.DiskNumber)
                it.SubItems.Add(If(d Is Nothing, "-", d.KindText))
                _list.Items.Add(it)
                If v.Letter = keep Then it.Selected = True
            Next
            If _list.SelectedItems.Count = 0 AndAlso _list.Items.Count > 0 Then _list.Items(0).Selected = True
            _list.EndUpdate()
            UpdateButtons()
        End Sub

        Private Sub UpdateButtons()
            Dim v = Selected()
            Dim running As Boolean = _cts IsNot Nothing
            For Each b In {_check, _fix, _opt, _analyze, _scan}
                b.Enabled = v IsNot Nothing AndAlso Not running
            Next
            _cancel.Enabled = running
            If v IsNot Nothing Then
                _opt.Text = If(v.IsSsd, "TRIM (SSD)", "Defragment")
                _analyze.Visible = Not v.IsSsd
                _scan.Enabled = _scan.Enabled AndAlso v.DiskNumber >= 0
            End If
        End Sub

        Private Sub Say(level As HealthLevel, text As String)
            _result.Text = text
            _result.ForeColor = If(level = HealthLevel.Unknown, UiTheme.TextPrimary, Ui.LevelColor(level))
        End Sub

        Private Sub AddLine(line As String)
            If InvokeRequired Then
                BeginInvoke(Sub() AddLine(line))
                Return
            End If
            If String.IsNullOrWhiteSpace(line) Then Return
            _out.AppendText(line & vbCrLf)
        End Sub

        Private Function Begin(title As String) As CancellationToken
            _cts = New CancellationTokenSource()
            _out.Clear()
            AddLine("== " & title & "  (" & DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture) & ")")
            Say(HealthLevel.Unknown, title & "...")
            _progress.Visible = True
            _progress.Style = ProgressBarStyle.Marquee
            UpdateButtons()
            Ui.Status(Me, title & "...")
            Return _cts.Token
        End Function

        Private Sub Finish()
            _cts?.Dispose()
            _cts = Nothing
            _progress.Visible = False
            UpdateButtons()
            Ui.Status(Me, "Ready")
        End Sub

        Private Async Function ChkdskAsync(fix As Boolean) As Task
            Dim v = Selected()
            If v Is Nothing Then Return
            Dim stdin As String = Nothing
            Dim args As String
            If Not fix Then
                args = v.Letter & " /scan"
            ElseIf v.IsSystem Then
                If MessageBox.Show(Me, "The Windows drive (" & v.Letter & ") can't be repaired while Windows runs. DiskSentry will schedule the repair for the next restart." & vbCrLf & vbCrLf &
                                   "At the next restart Windows checks and fixes the drive before it starts (this can take a while - don't turn the PC off). Schedule it?",
                                   "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
                args = v.Letter & " /f"
                stdin = "Y" & vbCrLf
            Else
                If MessageBox.Show(Me, "To repair " & v.Letter & ", it is taken offline for a moment: programs with files open on it lose access (save your work there first)." & vbCrLf & vbCrLf &
                                   "If it can't be taken offline, the repair is scheduled for the next restart. Repair now?",
                                   "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) <> DialogResult.OK Then Return
                args = v.Letter & " /f /x"
                stdin = "Y" & vbCrLf & "Y" & vbCrLf
            End If
            Dim ct = Begin(If(fix, "Repairing ", "Checking ") & v.Letter)
            Try
                Dim r = Await CommandRunner.RunAsync(CommandRunner.Sys32("chkdsk.exe"), args, AddressOf AddLine, ct, stdin)
                If r.Cancelled Then
                    Say(HealthLevel.Caution, "Stopped.")
                Else
                    Dim c = CheckParser.Chkdsk(r.Output, r.ExitCode)
                    Say(c.Level, v.Letter & ": " & c.Summary)
                End If
            Catch ex As Exception
                Say(HealthLevel.Caution, "Could not run chkdsk: " & ex.Message)
            Finally
                Finish()
            End Try
        End Function

        Private Async Function OptimizeAsync(analyzeOnly As Boolean) As Task
            Dim v = Selected()
            If v Is Nothing Then Return
            Dim args As String
            If analyzeOnly Then
                args = v.Letter & " /A /U /V"
            ElseIf v.IsSsd Then
                args = v.Letter & " /L /U /V"     ' retrim
            Else
                If MessageBox.Show(Me, "Defragmenting " & v.Letter & " can take from minutes to hours on a full hard disk. The PC stays usable but slower. Start?",
                                   "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
                args = v.Letter & " /O /U /V"
            End If
            Dim ct = Begin(If(analyzeOnly, "Analyzing ", If(v.IsSsd, "Sending TRIM to ", "Defragmenting ")) & v.Letter)
            Try
                Dim r = Await CommandRunner.RunAsync(CommandRunner.Sys32("defrag.exe"), args, AddressOf AddLine, ct)
                If r.Cancelled Then
                    Say(HealthLevel.Caution, "Stopped.")
                Else
                    Dim c = CheckParser.Optimize(r.Output, r.ExitCode, v.IsSsd AndAlso Not analyzeOnly)
                    Say(c.Level, v.Letter & ": " & If(analyzeOnly AndAlso r.ExitCode = 0, "Analysis done - see the fragmentation figures below.", c.Summary))
                End If
            Catch ex As Exception
                Say(HealthLevel.Caution, "Could not run Optimize drives: " & ex.Message)
            Finally
                Finish()
            End Try
        End Function

        Private Async Function SurfaceAsync() As Task
            Dim v = Selected()
            If v Is Nothing OrElse v.DiskNumber < 0 Then Return
            Dim d = _state.DiskByNumber(v.DiskNumber)
            If MessageBox.Show(Me, "The surface scan reads every block of disk " & v.DiskNumber & If(d IsNot Nothing, " (" & d.Model & ", " & Fmt.Bytes(d.SizeBytes) & ")", "") &
                               " and reports blocks that are slow or can't be read. It only reads - nothing is changed." & vbCrLf & vbCrLf &
                               If(d IsNot Nothing AndAlso Not d.IsSsd, "On a hard disk this takes a few hours (about 1-2 hours per TB).", "On an SSD it takes a few minutes per 100 GB.") &
                               " You can stop it at any time. Start?", "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
            Dim ct = Begin("Surface scan of disk " & v.DiskNumber)
            _progress.Style = ProgressBarStyle.Continuous
            _progress.Maximum = 1000
            Try
                Dim lastPct As Integer = -1
                Dim res = Await SurfaceScanner.RunAsync(v.DiskNumber,
                    Sub(done, total, mbps)
                        BeginInvoke(Sub()
                                        Dim pm As Integer = CInt(done * 1000L \ Math.Max(1, total))
                                        _progress.Value = Math.Min(1000, pm)
                                        Say(HealthLevel.Unknown, "Surface scan: " & (pm / 10.0).ToString("0.0", CultureInfo.InvariantCulture) & " %  (" & Fmt.Bytes(done) & " of " & Fmt.Bytes(total) & ", " & mbps.ToString("0", CultureInfo.InvariantCulture) & " MB/s)")
                                        If pm \ 50 <> lastPct Then
                                            lastPct = pm \ 50
                                            AddLine((pm / 10.0).ToString("0", CultureInfo.InvariantCulture) & " % read, " & mbps.ToString("0", CultureInfo.InvariantCulture) & " MB/s")
                                        End If
                                    End Sub)
                    End Sub, ct)
                For Each b In res.BadBlocks.Take(50)
                    AddLine("Unreadable at byte offset " & b.ToString("N0", CultureInfo.InvariantCulture) & " (LBA " & (b \ 512).ToString(CultureInfo.InvariantCulture) & ")")
                Next
                Say(res.Level, res.Summary())
                AddLine(res.Summary())
            Catch ex As Exception
                Log.Write("Surface scan failed", ex)
                Say(HealthLevel.Caution, "The surface scan could not run: " & ex.Message)
            Finally
                Finish()
            End Try
        End Function

        Public ReadOnly Property IsBusy As Boolean
            Get
                Return _cts IsNot Nothing
            End Get
        End Property

        Public Sub CancelWork()
            _cts?.Cancel()
        End Sub
    End Class
End Namespace
