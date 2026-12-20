Option Strict Off

Imports System.Drawing
Imports System.Linq
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace DiskSentry

    ''' <summary>Suggestions to lower SSD writes, with one-click fixes that can be undone.</summary>
    Public Class FixPage
        Inherits Panel

        Private ReadOnly _state As AppState
        Private ReadOnly _list As BufferedListView
        Private ReadOnly _detail As FlowLayoutPanel
        Private ReadOnly _info As Label
        Private _busy As Boolean

        Public Sub New(state As AppState)
            _state = state
            Dock = DockStyle.Fill
            Dim bar = Ui.Toolbar()
            Dim bScan = Ui.Btn("Check again", ButtonKind.Primary)
            _info = Ui.Lbl("", Ui.FontSmall, "muted")
            _info.Margin = Ui.DpxPad(6, 8, 0, 0)
            bar.Controls.AddRange({bScan, _info})
            AddHandler bScan.Click, Async Sub() Await ScanAsync()

            _list = Ui.List("Impact|90", "Suggestion|620", "Status|140")
            AddHandler _list.SelectedIndexChanged, Sub() ShowDetail()
            _detail = Ui.Stack()
            AddHandler _detail.Resize, Sub() Ui.FitStack(_detail)
            Dim split = Ui.Split()
            split.Orientation = Orientation.Horizontal
            split.Panel1.Controls.Add(_list)
            split.Panel2.Controls.Add(_detail)
            AddHandler HandleCreated, Sub()
                                          Try
                                              split.SplitterDistance = Ui.Dpx(260)
                                          Catch
                                          End Try
                                      End Sub
            Controls.Add(split)
            Controls.Add(bar)
            AddHandler _state.AdviceChanged, Sub() Fill()
            AddHandler VisibleChanged, Async Sub()
                                           If Visible AndAlso Not _state.AdviceLoaded AndAlso _state.DisksLoaded Then Await ScanAsync()
                                       End Sub
        End Sub

        Public Async Function ScanAsync() As Task
            If _busy Then Return
            _busy = True
            _info.Text = "Checking page file, hibernation, caches and the write history..."
            Try
                Await _state.LoadAdviceAsync()
            Catch ex As Exception
                Log.Write("Suggestions failed", ex)
                _info.Text = "Checking failed: " & ex.Message
            Finally
                _busy = False
            End Try
        End Function

        Private Sub Fill()
            Dim keep As String = If(_list.SelectedItems.Count > 0, DirectCast(_list.SelectedItems(0).Tag, Advice).Id, "")
            _list.BeginUpdate()
            _list.Items.Clear()
            For Each a In _state.Advice
                Dim it As New ListViewItem(If(a.IsApplied, "-", a.Impact.ToString())) With {.Tag = a, .UseItemStyleForSubItems = False}
                it.SubItems(0).ForeColor = If(a.IsApplied, UiTheme.TextMuted, Ui.ImpactColor(a.Impact))
                it.SubItems(0).Font = Ui.FontBold
                Dim t = it.SubItems.Add(a.Title)
                If a.IsApplied Then t.ForeColor = UiTheme.TextMuted
                Dim st = it.SubItems.Add(If(a.Kind = AdviceKind.Info, If(a.IsApplied, "Info", "To check"), If(a.IsApplied, "OK / done", If(a.Kind = AdviceKind.Command, "Can fix", "Open to change"))))
                st.ForeColor = If(a.IsApplied, UiTheme.Green, UiTheme.TextPrimary)
                _list.Items.Add(it)
                If a.Id = keep Then it.Selected = True
            Next
            If _list.SelectedItems.Count = 0 AndAlso _list.Items.Count > 0 Then _list.Items(0).Selected = True
            _list.EndUpdate()
            Dim open = _state.Advice.Where(Function(a) Not a.IsApplied).Count()
            _info.Text = If(open = 0, "Nothing to change.", open & " suggestion(s). The biggest wins are at the top.")
            ShowDetail()
        End Sub

        Private Sub ShowDetail()
            _detail.SuspendLayout()
            Ui.ClearPanel(_detail)
            Dim w As Integer = Math.Max(300, _detail.ClientSize.Width - Ui.Dpx(60))
            Dim a = If(_list.SelectedItems.Count > 0, TryCast(_list.SelectedItems(0).Tag, Advice), Nothing)
            If a Is Nothing Then
                _detail.Controls.Add(Ui.Para(If(_state.AdviceLoaded, "Select a suggestion.", "Checking..."), w, Ui.FontBody, "muted"))
            Else
                _detail.Controls.Add(Ui.Para(a.Title, w, Ui.FontSection))
                _detail.Controls.Add(Ui.Para(a.Detail, w))
                If a.SavedBytes > 0 Then _detail.Controls.Add(Ui.Para("Size involved: " & Fmt.Bytes(a.SavedBytes), w, Ui.FontSmall, "muted"))
                Dim row As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = Ui.DpxPad(0, 8, 0, 0), .BackColor = Color.Transparent}
                Select Case a.Kind
                    Case AdviceKind.Command
                        If Not a.IsApplied Then
                            Dim b = Ui.Btn(a.ApplyLabel, ButtonKind.Primary)
                            AddHandler b.Click, Async Sub() Await RunAsync(a, a.ApplyCommand, a.ApplyLabel)
                            row.Controls.Add(b)
                        ElseIf a.UndoCommand <> "" Then
                            Dim u = Ui.Btn("Undo: turn it back on", ButtonKind.Neutral)
                            If a.Id = "temp" Then u.Text = "Undo: TEMP back to the system drive"
                            u.Width = TextRenderer.MeasureText(u.Text, u.Font).Width + Ui.Dpx(30)
                            AddHandler u.Click, Async Sub() Await RunAsync(a, a.UndoCommand, u.Text)
                            row.Controls.Add(u)
                        End If
                    Case AdviceKind.Open
                        If a.OpenTarget <> "" Then
                            Dim b = Ui.Btn(a.ApplyLabel, ButtonKind.Primary)
                            Dim target As String = a.OpenTarget
                            AddHandler b.Click, Sub() FixRunner.Open(target)
                            row.Controls.Add(b)
                        End If
                End Select
                If row.Controls.Count > 0 Then _detail.Controls.Add(row)
            End If
            UiTheme.Apply(_detail)
            _detail.ResumeLayout()
        End Sub

        Private Async Function RunAsync(a As Advice, command As String, label As String) As Task
            If MessageBox.Show(Me, label & "?" & vbCrLf & vbCrLf & "DiskSentry runs:" & vbCrLf & command & vbCrLf & vbCrLf & "You can undo it here later.",
                               "DiskSentry", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) <> DialogResult.OK Then Return
            Dim r = Await Task.Run(Function() CommandRunner.RunCmd(command))
            Log.Write("Fix '" & a.Id & "': " & command & " -> " & r.ExitCode & " " & r.Output)
            If r.ExitCode <> 0 Then
                MessageBox.Show(Me, "It didn't work (code " & r.ExitCode & "):" & vbCrLf & vbCrLf & r.Output, "DiskSentry", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Else
                Ui.Status(Me, "Done: " & label)
            End If
            Await ScanAsync()
        End Function
    End Class
End Namespace
